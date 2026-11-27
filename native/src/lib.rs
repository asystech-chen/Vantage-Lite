//! Vantage Lite 内容过滤内核 —— adblock-rust 的 C ABI 封装。
//!
//! 设计约束：
//! - 本库**不携带任何过滤规则**，所有规则由调用方（用户导入/手写/订阅）提供。
//! - 每次调用都做 panic 兜底：解析失败、异常规则一律按“放行”处理，不允许把宿主带崩。
//! - 引擎可序列化缓存，启动时反序列化，避免重复解析。
//!
//! 线程：`single-thread` 特性已关闭，`Engine` 为 Send + Sync，
//! 允许后台线程构建后交给 UI 线程使用。

use std::ffi::{CStr, CString};
use std::os::raw::{c_char, c_int, c_void};
use std::panic::{self, AssertUnwindSafe};
use std::ptr;
use std::slice;

use adblock::engine::Engine;
use adblock::lists::{FilterFormat, FilterSet, ParseOptions};
use adblock::request::Request;

mod resolver;

static INIT: std::sync::Once = std::sync::Once::new();

fn ensure_resolver() {
    INIT.call_once(|| {
        // 使用内置轻量解析器（不依赖 psl）。重复设置会被忽略。
        let _ = adblock::url_parser::set_domain_resolver(Box::new(resolver::LiteResolver));
    });
}

const VL_OK: c_int = 0;
const VL_ERR: c_int = -1;

pub struct VlEngine {
    engine: Engine,
}

fn bytes<'a>(p: *const u8, len: usize) -> &'a [u8] {
    if p.is_null() || len == 0 {
        &[]
    } else {
        unsafe { slice::from_raw_parts(p, len) }
    }
}

fn utf8(p: *const u8, len: usize) -> String {
    String::from_utf8_lossy(bytes(p, len)).into_owned()
}

unsafe fn cstr(p: *const c_char) -> String {
    if p.is_null() {
        String::new()
    } else {
        CStr::from_ptr(p).to_string_lossy().into_owned()
    }
}

#[no_mangle]
pub extern "C" fn vl_create() -> *mut c_void {
    ensure_resolver();
    let handle = VlEngine {
        engine: Engine::default(),
    };
    Box::into_raw(Box::new(handle)).cast::<c_void>()
}

#[no_mangle]
pub unsafe extern "C" fn vl_destroy(handle: *mut c_void) {
    if !handle.is_null() {
        drop(Box::from_raw(handle.cast::<VlEngine>()));
    }
}

/// 用两段规则文本重建引擎。
///
/// - `standard_*`：ABP / uBO 语法（含 cosmetic 规则）
/// - `hosts_*`：Hosts 语法（`0.0.0.0 domain`）
///
/// 返回 0 成功，-1 失败（失败时保留原引擎内容）。
#[no_mangle]
pub unsafe extern "C" fn vl_build(
    handle: *mut c_void,
    standard_ptr: *const u8,
    standard_len: usize,
    hosts_ptr: *const u8,
    hosts_len: usize,
) -> c_int {
    if handle.is_null() {
        return VL_ERR;
    }
    let standard = utf8(standard_ptr, standard_len);
    let hosts = utf8(hosts_ptr, hosts_len);

    let built = panic::catch_unwind(AssertUnwindSafe(|| {
        let mut set = FilterSet::new(false);
        if !standard.trim().is_empty() {
            set.add_filter_list(standard, ParseOptions::default());
        }
        if !hosts.trim().is_empty() {
            set.add_filter_list(
                hosts,
                ParseOptions {
                    format: FilterFormat::Hosts,
                    ..ParseOptions::default()
                },
            );
        }
        Engine::new_with_filter_set(set)
    }));

    match built {
        Ok(engine) => {
            (*handle.cast::<VlEngine>()).engine = engine;
            VL_OK
        }
        Err(_) => VL_ERR,
    }
}

/// 序列化当前引擎（调用方用 `vl_free_bytes` 释放）。
#[no_mangle]
pub unsafe extern "C" fn vl_serialize(
    handle: *mut c_void,
    out_ptr: *mut *mut u8,
    out_len: *mut usize,
) -> c_int {
    if handle.is_null() || out_ptr.is_null() || out_len.is_null() {
        return VL_ERR;
    }
    let engine = &(*handle.cast::<VlEngine>()).engine;
    let data = panic::catch_unwind(AssertUnwindSafe(|| engine.serialize()));
    match data {
        Ok(vec) => {
            let boxed = vec.into_boxed_slice();
            *out_len = boxed.len();
            *out_ptr = Box::into_raw(boxed).cast::<u8>();
            VL_OK
        }
        Err(_) => VL_ERR,
    }
}

#[no_mangle]
pub unsafe extern "C" fn vl_free_bytes(p: *mut u8, len: usize) {
    if !p.is_null() {
        drop(Vec::from_raw_parts(p, len, len));
    }
}

/// 从缓存反序列化。返回 0 成功，-1 失败（失败时保留原引擎内容）。
#[no_mangle]
pub unsafe extern "C" fn vl_deserialize(
    handle: *mut c_void,
    data_ptr: *const u8,
    data_len: usize,
) -> c_int {
    if handle.is_null() || data_ptr.is_null() || data_len == 0 {
        return VL_ERR;
    }
    let data = bytes(data_ptr, data_len);
    let engine = &mut (*handle.cast::<VlEngine>()).engine;
    match panic::catch_unwind(AssertUnwindSafe(|| engine.deserialize(data))) {
        Ok(Ok(())) => VL_OK,
        _ => VL_ERR,
    }
}

/// 判定单条请求。返回 1 = 拦截，0 = 放行。
#[no_mangle]
pub unsafe extern "C" fn vl_check(
    handle: *mut c_void,
    url: *const c_char,
    source_url: *const c_char,
    request_type: *const c_char,
    method: *const c_char,
) -> c_int {
    if handle.is_null() {
        return 0;
    }
    let url = cstr(url);
    if url.is_empty() {
        return 0;
    }
    let source = cstr(source_url);
    let rtype = cstr(request_type);
    let rmethod = cstr(method);
    let engine = &(*handle.cast::<VlEngine>()).engine;

    let blocked = panic::catch_unwind(AssertUnwindSafe(|| {
        match Request::new(&url, &source, &rtype, &rmethod) {
            Ok(req) => engine.check_network_request(&req).should_block(),
            Err(_) => false,
        }
    }));

    match blocked {
        Ok(true) => 1,
        _ => 0,
    }
}

/// 站点级隐藏选择器（换行分隔，调用方用 `vl_free_string` 释放）。
#[no_mangle]
pub unsafe extern "C" fn vl_cosmetic_selectors(
    handle: *mut c_void,
    page_url: *const c_char,
    out_len: *mut usize,
) -> *mut c_char {
    if out_len.is_null() {
        return ptr::null_mut();
    }
    *out_len = 0;
    if handle.is_null() {
        return ptr::null_mut();
    }
    let url = cstr(page_url);
    let engine = &(*handle.cast::<VlEngine>()).engine;

    let built = panic::catch_unwind(AssertUnwindSafe(|| {
        let res = engine.url_cosmetic_resources(&url);
        let mut out = String::new();
        for selector in &res.hide_selectors {
            out.push_str(selector);
            out.push('\n');
        }
        for action in &res.procedural_actions {
            out.push_str(action);
            out.push('\n');
        }
        out
    }));

    match built {
        Ok(text) => {
            *out_len = text.len();
            CString::new(text).map(|s| s.into_raw()).unwrap_or(ptr::null_mut())
        }
        Err(_) => ptr::null_mut(),
    }
}

/// 脚本注入（uBO scriptlet 等；调用方用 `vl_free_string` 释放）。
#[no_mangle]
pub unsafe extern "C" fn vl_cosmetic_script(
    handle: *mut c_void,
    page_url: *const c_char,
    out_len: *mut usize,
) -> *mut c_char {
    if out_len.is_null() {
        return ptr::null_mut();
    }
    *out_len = 0;
    if handle.is_null() {
        return ptr::null_mut();
    }
    let url = cstr(page_url);
    let engine = &(*handle.cast::<VlEngine>()).engine;

    let built = panic::catch_unwind(AssertUnwindSafe(|| {
        engine.url_cosmetic_resources(&url).injected_script
    }));

    match built {
        Ok(text) => {
            if text.is_empty() {
                return ptr::null_mut();
            }
            *out_len = text.len();
            CString::new(text).map(|s| s.into_raw()).unwrap_or(ptr::null_mut())
        }
        Err(_) => ptr::null_mut(),
    }
}

/// 当前页面是否禁用通用规则（`$generichide`）。1 = 禁用。
#[no_mangle]
pub unsafe extern "C" fn vl_generichide(handle: *mut c_void, page_url: *const c_char) -> c_int {
    if handle.is_null() {
        return 0;
    }
    let url = cstr(page_url);
    let engine = &(*handle.cast::<VlEngine>()).engine;
    match panic::catch_unwind(AssertUnwindSafe(|| {
        engine.url_cosmetic_resources(&url).generichide
    })) {
        Ok(true) => 1,
        _ => 0,
    }
}

#[no_mangle]
pub unsafe extern "C" fn vl_free_string(p: *mut c_char) {
    if !p.is_null() {
        drop(CString::from_raw(p));
    }
}

static VERSION: &[u8] = b"vantage_adblock 0.1.0 (adblock-rust 0.13.6)\0";

#[no_mangle]
pub extern "C" fn vl_version() -> *const c_char {
    VERSION.as_ptr().cast::<c_char>()
}

#[cfg(test)]
mod engine_tests {
    use super::*;

    fn engine_with(rule_text: &str) -> Engine {
        ensure_resolver();
        let mut set = FilterSet::new(false);
        set.add_filter_list(rule_text.to_string(), ParseOptions::default());
        Engine::new_with_filter_set(set)
    }

    fn blocked(engine: &Engine, url: &str, source: &str, kind: &str) -> bool {
        let req = Request::new(url, source, kind, "GET").expect("request");
        engine.check_network_request(&req).should_block()
    }

    #[test]
    fn blocks_matching_host() {
        let engine = engine_with("||ads.example.com^");
        assert!(blocked(&engine, "https://ads.example.com/x.js", "https://example.com/", "script"));
        assert!(!blocked(&engine, "https://example.com/a.js", "https://example.com/", "script"));
    }

    #[test]
    fn third_party_uses_resolver() {
        let engine = engine_with("||tracker.com^$third-party");
        // 同站：不拦
        assert!(!blocked(&engine, "https://tracker.com/p.gif", "https://ads.tracker.com/", "image"));
        // 跨站：拦
        assert!(blocked(&engine, "https://tracker.com/p.gif", "https://other.com/", "image"));
    }

    #[test]
    fn cosmetic_selectors_available() {
        let engine = engine_with("example.com##.ad-banner");
        let res = engine.url_cosmetic_resources("https://example.com/page");
        assert!(res.hide_selectors.iter().any(|s| s == ".ad-banner"));
    }

    #[test]
    fn serialize_roundtrip() {
        let engine = engine_with("||ads.example.com^");
        let data = engine.serialize();
        let mut restored = Engine::default();
        restored.deserialize(&data).expect("deserialize");
        assert!(blocked(&restored, "https://ads.example.com/x.js", "https://example.com/", "script"));
    }

    #[test]
    fn hosts_format_parses() {
        ensure_resolver();
        let mut set = FilterSet::new(false);
        set.add_filter_list(
            "0.0.0.0 ads.example.org\n".to_string(),
            ParseOptions { format: FilterFormat::Hosts, ..ParseOptions::default() },
        );
        let engine = Engine::new_with_filter_set(set);
        assert!(blocked(&engine, "https://ads.example.org/p.js", "https://example.org/", "script"));
    }
}
