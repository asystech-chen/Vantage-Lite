//! 轻量域名解析器：替代 adblock-rust 内置的 psl（公共后缀表，约 650KB）。
//!
//! 规则：默认“最后一段即公共后缀”；只对常见多段后缀（co.uk / com.cn …）做特殊处理。
//! 已知取舍：不包含 PSL 的 private 段（github.io、s3.amazonaws.com 等），
//! 这些站点上的“同站判断”会偏宽松，属可接受误差。

use adblock::url_parser::ResolvesDomain;

/// 常见多段公共后缀（按字母序，二分查找）。
const MULTI_SUFFIXES: &[&str] = &[
    "ac.cn", "ac.jp", "ac.kr", "ac.nz", "ac.th", "ac.uk",
    "ah.cn", "asn.au", "bj.cn", "co.in", "co.jp", "co.kr",
    "co.nz", "co.th", "co.uk", "co.za", "com.ar", "com.au",
    "com.bo", "com.br", "com.cn", "com.co", "com.ec", "com.eg",
    "com.es", "com.hk", "com.id", "com.mo", "com.mx", "com.my",
    "com.pe", "com.ph", "com.pl", "com.py", "com.ru", "com.sa",
    "com.sg", "com.tr", "com.tw", "com.ua", "com.uy", "com.ve",
    "com.vn", "cq.cn", "ed.jp", "edu.au", "edu.br", "edu.cn",
    "edu.co", "edu.ec", "edu.es", "edu.hk", "edu.mx", "edu.my",
    "edu.pe", "edu.ph", "edu.pl", "edu.sg", "edu.tr", "edu.tw",
    "edu.ua", "edu.vn", "fj.cn", "gd.cn", "geek.nz", "gen.in",
    "go.id", "go.jp", "go.kr", "go.th", "gob.es", "gob.mx",
    "gob.pe", "gov.au", "gov.br", "gov.cn", "gov.co", "gov.hk",
    "gov.il", "gov.in", "gov.mo", "gov.my", "gov.ph", "gov.sg",
    "gov.tr", "gov.tw", "gov.uk", "gov.vn", "govt.nz", "gp.cn",
    "gr.jp", "gs.cn", "gx.cn", "gz.cn", "ha.cn", "hb.cn",
    "he.cn", "hi.cn", "hk.cn", "hl.cn", "hn.cn", "id.au",
    "idv.hk", "idv.tw", "in.th", "ind.in", "jl.cn", "js.cn",
    "jx.cn", "kiev.ua", "lg.jp", "ln.cn", "ltd.uk", "me.uk",
    "mil.cn", "mo.cn", "my.id", "ne.jp", "ne.kr", "net.au",
    "net.br", "net.cn", "net.co", "net.hk", "net.id", "net.in",
    "net.mx", "net.my", "net.nz", "net.pe", "net.ph", "net.pl",
    "net.ru", "net.sg", "net.tr", "net.tw", "net.ua", "net.vn",
    "net.za", "nhs.uk", "nm.cn", "nom.es", "nx.cn", "or.id",
    "or.jp", "or.kr", "or.th", "org.au", "org.br", "org.cn",
    "org.co", "org.es", "org.hk", "org.il", "org.in", "org.mo",
    "org.mx", "org.my", "org.nz", "org.pe", "org.ph", "org.pl",
    "org.ru", "org.sg", "org.tr", "org.tw", "org.ua", "org.uk",
    "org.vn", "org.za", "per.sg", "plc.uk", "police.uk", "pp.ru",
    "qh.cn", "re.kr", "sc.cn", "sch.uk", "school.nz", "sd.cn",
    "sh.cn", "sn.cn", "sx.cn", "tj.cn", "tw.cn", "web.id",
    "web.za", "xj.cn", "xz.cn", "yn.cn", "zj.cn",
];

fn is_multi_suffix(candidate: &str) -> bool {
    MULTI_SUFFIXES.binary_search(&candidate).is_ok()
}

/// 返回公共后缀在 host 中的起始下标（字节）。
fn suffix_start(host: &str) -> usize {
    let last_dot = match host.rfind('.') {
        Some(i) => i,
        None => return 0,
    };
    // 尝试“最后两段”是否为已知多段后缀
    let before = &host[..last_dot];
    if let Some(prev_dot) = before.rfind('.') {
        let two = &host[prev_dot + 1..];
        if is_multi_suffix(two) {
            return prev_dot + 1;
        }
    }
    last_dot + 1
}

pub struct LiteResolver;

impl ResolvesDomain for LiteResolver {
    fn get_host_domain(&self, host: &str) -> (usize, usize) {
        let n = host.len();
        if n == 0 {
            return (0, 0);
        }
        let s = suffix_start(host);
        if s == 0 || s >= n {
            return (0, n);
        }
        // 后缀前面必须是域名标签；取该标签的起点
        let before = &host[..s - 1];
        match before.rfind('.') {
            Some(i) => (i + 1, n),
            None => (0, n),
        }
    }

    fn is_public_suffix(&self, domain: &str) -> bool {
        if !domain.contains('.') {
            return true;
        }
        is_multi_suffix(domain)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn plain_domains() {
        let r = LiteResolver;
        assert_eq!(r.get_host_domain("example.com"), (0, 11));
        assert_eq!(r.get_host_domain("a.b.example.com"), (4, 15));
        assert_eq!(r.get_host_domain("localhost"), (0, 9));
        assert_eq!(r.get_host_domain(""), (0, 0));
    }

    #[test]
    fn multi_label_suffixes() {
        let r = LiteResolver;
        assert_eq!(r.get_host_domain("a.b.co.uk"), (2, 9));
        assert_eq!(r.get_host_domain("foo.com.cn"), (0, 10));
        assert_eq!(r.get_host_domain("a.b.foo.com.cn"), (4, 14));
        assert!(r.is_public_suffix("com"));
        assert!(r.is_public_suffix("co.uk"));
        assert!(!r.is_public_suffix("example.com"));
        assert!(!r.is_public_suffix("example.co.uk"));
    }

    #[test]
    fn suffix_table_sorted() {
        let mut sorted = MULTI_SUFFIXES.to_vec();
        sorted.sort_unstable();
        assert_eq!(MULTI_SUFFIXES, &sorted[..], "MULTI_SUFFIXES 必须保持有序（二分查找依赖）");
    }
}
