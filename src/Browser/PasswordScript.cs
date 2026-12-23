namespace VantageLite.Browser
{
    /// <summary>
    /// 页面内密码脚本：请求/自动填充保存的密码，捕获登录表单提交并交给宿主弹出保存条。
    /// 依赖：宿主 web message。改动注意：提示条用 closed shadow DOM，页面无法读取或伪造按钮。
    /// </summary>
    public static class PasswordScript
    {
        public const string Source = @"
(function(){
  if (window.__vantagePassword) { return; }
  window.__vantagePassword = true;
  var origin = '';
  try { origin = location.origin || ''; } catch (e) { return; }
  if (!/^https?:/i.test(origin)) { return; }

  var entries = [];
  var lastSent = '';
  var promptBox = null;
  var chooser = null;
  var toastBox = null;

  function post(o){
    try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { }
  }

  function visible(el){
    if (!el || el.disabled || el.readOnly) { return false; }
    var rect = el.getBoundingClientRect();
    return rect.width > 0 && rect.height > 0;
  }

  function passwordFields(){
    var list = document.querySelectorAll('input[type=password]');
    var out = [];
    for (var i = 0; i < list.length; i++) { if (visible(list[i])) { out.push(list[i]); } }
    return out;
  }

  function containerOf(field){
    var form = field.closest ? field.closest('form') : null;
    if (form) { return form; }
    var node = field.parentNode;
    for (var i = 0; i < 4 && node && node.querySelectorAll; i++) {
      if (node.querySelectorAll('input').length >= 2) { return node; }
      node = node.parentNode;
    }
    return document;
  }

  function usernameFieldFor(passwordField){
    var root = containerOf(passwordField);
    var list = root.querySelectorAll('input');
    var fallback = null;
    for (var i = 0; i < list.length; i++) {
      var el = list[i];
      var type = (el.type || '').toLowerCase();
      if ((type !== 'text' && type !== 'email' && type !== 'tel') || !visible(el)) { continue; }
      var ac = (el.getAttribute('autocomplete') || '').toLowerCase();
      var name = ((el.name || '') + ' ' + (el.id || '')).toLowerCase();
      if (ac === 'username' || ac === 'email') { return el; }
      if (name.indexOf('user') >= 0 || name.indexOf('email') >= 0 || name.indexOf('login') >= 0 || name.indexOf('account') >= 0) { return el; }
      if (!fallback && el.compareDocumentPosition(passwordField) & Node.DOCUMENT_POSITION_FOLLOWING) { fallback = el; }
    }
    return fallback;
  }

  function setValue(el, value){
    if (!el) { return; }
    var proto = Object.getPrototypeOf(el);
    var desc = Object.getOwnPropertyDescriptor(proto, 'value');
    if (desc && desc.set) {
      desc.set.call(el, value);
    } else {
      el.value = value;
    }
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  }

  function fillEntry(passwordField, entry){
    if (!passwordField || !entry) { return; }
    if (entry.user) {
      var user = usernameFieldFor(passwordField);
      if (user && !user.value) { setValue(user, entry.user); }
    }
    if (!passwordField.value) { setValue(passwordField, entry.pass); }
  }

  function tryFill(){
    if (!entries.length) { return; }
    var fields = passwordFields();
    if (!fields.length) { return; }
    if (entries.length === 1) {
      for (var i = 0; i < fields.length; i++) {
        if (!fields[i].value && !(usernameFieldFor(fields[i]) || {}).value) { fillEntry(fields[i], entries[0]); }
      }
    }
  }

  function showChooser(field){
    hideChooser();
    if (entries.length < 2) { return; }
    var host = document.createElement('div');
    host.style.position = 'absolute';
    var rect = field.getBoundingClientRect();
    host.style.left = (rect.left + window.scrollX) + 'px';
    host.style.top = (rect.bottom + window.scrollY + 2) + 'px';
    host.style.zIndex = '2147483647';
    var root = host.attachShadow({ mode: 'closed' });
    var style = document.createElement('style');
    style.textContent = '.box{background:#fff;color:#111;border:1px solid #bbb;border-radius:6px;'
      + 'box-shadow:0 6px 18px rgba(0,0,0,.25);font:13px system-ui,sans-serif;min-width:160px;overflow:hidden}'
      + '.item{padding:8px 12px;cursor:pointer;white-space:nowrap;max-width:280px;overflow:hidden;text-overflow:ellipsis}'
      + '.item:hover{background:#e8f0fe}';
    root.appendChild(style);
    var box = document.createElement('div');
    box.className = 'box';
    for (var i = 0; i < entries.length; i++) {
      (function(entry){
        var item = document.createElement('div');
        item.className = 'item';
        item.textContent = entry.user || '(无用户名)';
        item.addEventListener('mousedown', function(e){ e.preventDefault(); fillEntry(field, entry); hideChooser(); });
        box.appendChild(item);
      })(entries[i]);
    }
    root.appendChild(box);
    document.documentElement.appendChild(host);
    chooser = host;
  }

  function hideChooser(){
    if (chooser && chooser.parentNode) { chooser.parentNode.removeChild(chooser); }
    chooser = null;
  }

  function showToast(text){
    if (!text) { return; }
    if (toastBox && toastBox.parentNode) { toastBox.parentNode.removeChild(toastBox); }
    var host = document.createElement('div');
    host.style.position = 'fixed';
    host.style.right = '18px';
    host.style.bottom = '18px';
    host.style.zIndex = '2147483647';
    var root = host.attachShadow({ mode: 'closed' });
    var box = document.createElement('div');
    box.textContent = text;
    box.style.cssText = 'background:#222;color:#fff;padding:10px 14px;border-radius:6px;font:13px system-ui,sans-serif;'
      + 'box-shadow:0 6px 18px rgba(0,0,0,.35);max-width:320px';
    root.appendChild(box);
    document.documentElement.appendChild(host);
    toastBox = host;
    setTimeout(function(){ if (host.parentNode) { host.parentNode.removeChild(host); } }, 2600);
  }

  function showPrompt(msg){
    if (promptBox && promptBox.parentNode) { promptBox.parentNode.removeChild(promptBox); }
    var host = document.createElement('div');
    host.style.position = 'fixed';
    host.style.top = '10px';
    host.style.right = '18px';
    host.style.zIndex = '2147483647';
    var root = host.attachShadow({ mode: 'closed' });
    var style = document.createElement('style');
    style.textContent = '.box{background:#fff;color:#111;border:1px solid #bbb;border-radius:8px;'
      + 'box-shadow:0 8px 24px rgba(0,0,0,.3);padding:10px 12px;font:13px system-ui,sans-serif;max-width:340px}'
      + '.t{font-weight:600;margin-bottom:2px}.u{color:#666;font-size:12px;word-break:break-all;margin-bottom:8px}'
      + '.b{display:flex;gap:8px}.b button{font:12px system-ui,sans-serif;padding:4px 10px;border-radius:4px;'
      + 'border:1px solid #bbb;background:#f3f3f3;color:#111;cursor:pointer}'
      + '.b button.p{background:#0b62d6;border-color:#0b62d6;color:#fff;font-weight:600}';
    root.appendChild(style);
    var box = document.createElement('div');
    box.className = 'box';
    var title = document.createElement('div');
    title.className = 't';
    title.textContent = msg.title || '';
    box.appendChild(title);
    if (msg.user) {
      var user = document.createElement('div');
      user.className = 'u';
      user.textContent = msg.user;
      box.appendChild(user);
    }
    var row = document.createElement('div');
    row.className = 'b';
    var save = document.createElement('button');
    save.className = 'p';
    save.textContent = msg.saveText || 'Save';
    save.addEventListener('click', function(){ answer(true); });
    var never = document.createElement('button');
    never.textContent = msg.neverText || 'Not now';
    never.addEventListener('click', function(){ answer(false); });
    row.appendChild(save);
    row.appendChild(never);
    box.appendChild(row);
    root.appendChild(box);
    document.documentElement.appendChild(host);
    promptBox = host;
    function answer(accept){
      if (promptBox && promptBox.parentNode) { promptBox.parentNode.removeChild(promptBox); }
      promptBox = null;
      post({ cmd: 'pwdPromptAnswer', accept: accept ? true : false });
    }
  }

  function findPasswordWithValue(target){
    var list = [];
    if (target) {
      var root = containerOf(target);
      var inner = root.querySelectorAll ? root.querySelectorAll('input[type=password]') : [];
      for (var i = 0; i < inner.length; i++) { list.push(inner[i]); }
    }
    var all = passwordFields();
    for (var j = 0; j < all.length; j++) { if (list.indexOf(all[j]) < 0) { list.push(all[j]); } }
    for (var k = 0; k < list.length; k++) { if (list[k].value) { return list[k]; } }
    return null;
  }

  function reportCandidate(target){
    var field = findPasswordWithValue(target);
    if (!field || !field.value) { return; }
    var userField = usernameFieldFor(field);
    var user = userField ? (userField.value || '') : '';
    var key = origin + '|' + user + '|' + field.value;
    if (key === lastSent) { return; }
    lastSent = key;
    post({ cmd: 'pwdCandidate', origin: origin, user: user, pass: field.value });
  }

  document.addEventListener('submit', function(e){ reportCandidate(e.target); }, true);
  document.addEventListener('keydown', function(e){
    if (e.key === 'Enter' && e.target && (e.target.type || '').toLowerCase() === 'password') {
      var target = e.target;
      setTimeout(function(){ reportCandidate(target); }, 50);
    }
  }, true);

  document.addEventListener('focusin', function(e){
    var el = e.target;
    if (!el || !el.tagName || el.tagName.toLowerCase() !== 'input') { return; }
    var type = (el.type || '').toLowerCase();
    if (type === 'password' || (usernameFieldFor(el) && entries.length > 1)) {
      if (entries.length > 1) { showChooser(el); }
    }
  }, true);

  document.addEventListener('mousedown', function(e){ if (chooser && e.target !== chooser) { hideChooser(); } }, true);

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', function(e){
      var d = e.data;
      if (typeof d !== 'string' || d.charAt(0) !== '{') { return; }
      var o;
      try { o = JSON.parse(d); } catch (x) { return; }
      if (!o || !o.cmd) { return; }
      if (o.cmd === 'pwdData') {
        entries = o.entries || [];
        setTimeout(tryFill, 0);
        setTimeout(tryFill, 800);
        setTimeout(tryFill, 2000);
      } else if (o.cmd === 'pwdPrompt') {
        showPrompt(o);
      } else if (o.cmd === 'pwdToast') {
        showToast(o.text);
      }
    });
    post({ cmd: 'pwdRequest', origin: origin });
  }
})();
";
    }
}
