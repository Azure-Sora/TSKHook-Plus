// Runs only in the game manual. The site owns navigation and the original
// article (an embed). Leave its contents, URLs, handlers and scroll state alone.
(function () {
    "use strict";
    const slot = Symbol.for("TSKHook.handbook.1");
    const prior = window[slot];
    if (prior && prior.current()) return prior.menu;
    if (prior) prior.clear();

    const frame = document.querySelector("iframe.main_block_front");
    const d = frame && frame.contentDocument;
    if (!d || !d.body) return "";
    const nav = d.querySelector(".navi_help_inner");
    const detail = d.querySelector(".outer_help_main.help_detail");
    if (!nav || !detail || !detail.querySelector("embed.outer_help_main_display")) return "";
    const entries = [];
    let section = "";
    const walker = d.createTreeWalker(nav, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        const el = node.parentElement;
        const name = node.data.trim();
        if (!name || !el || !el.closest(".navi_help_inner_list")) continue;
        if (el.closest("script,style,noscript,input,textarea,form,option,[contenteditable]")) continue;
        const article = el.tagName === "A" && el.closest("nav li");
        if (!article && el.tagName !== "DIV") continue;
        if (entries.length >= 192 || name.length > 96 || (article && !section)) return "";
        if (!article) section = name;
        entries.push({ node, el, name, parent: article ? section : "", original: node.data });
    }
    if (!entries.some(e => e.parent)) return "";
    const menu = JSON.stringify(entries.map(e => [e.parent, e.name]));

    let root, page, head, tag, flip, content, observer, displayed, jump, list;
    let dirty = false;
    let originalMode = false;
    let strings = [];
    const make = (parent, kind, style, value) => {
        const el = d.createElement(kind);
        el.style.cssText = style;
        if (value) el.textContent = value;
        parent.appendChild(el);
        return el;
    };
    const blue = "#1c4186";
    const font = '"Microsoft YaHei UI","Microsoft YaHei","Noto Sans CJK SC",sans-serif';
    function current() {
        return !dirty && frame.contentDocument === d && nav.isConnected && detail.isConnected &&
            entries.every(e => e.node.isConnected && (e.node.data === e.original || e.node.data === e.rendered));
    }
    function toggleList(open) {
        if (!list) return;
        list.style.display = open ? "grid" : "none";
        jump.setAttribute("aria-expanded", String(open));
    }
    function place() {
        if (!root) return;
        const r = detail.getBoundingClientRect();
        if (r.width < 300 || r.height < 140 || !displayed) {
            root.style.display = "none";
            return;
        }
        Object.assign(root.style, {
            display: "block", left: (r.left + 2) + "px", top: (r.top + 2) + "px",
            width: (r.width - 4) + "px", height: (r.height - 4) + "px"
        });
        page.style.display = originalMode ? "none" : "block";
        flip.textContent = originalMode ? strings[1] : strings[0];
        flip.setAttribute("aria-pressed", String(originalMode));
        if (!originalMode) {
            head.style.fontSize = "23px";
            if (head.scrollWidth > head.clientWidth)
                head.style.fontSize = Math.max(14, Math.floor(23 * head.clientWidth / head.scrollWidth)) + "px";
        }
    }
    function create() {
        root = make(d.body, "div", "position:fixed;display:none;z-index:10000;pointer-events:none;overflow:hidden;border-radius:5px");
        const layer = root.attachShadow ? root.attachShadow({mode:"open"}) : root;
        page = make(layer, "section", "position:absolute;inset:0;background:#fff;color:#253964;pointer-events:auto;font-family:" + font);
        page.setAttribute("lang", "zh");
        head = make(page, "div", "position:absolute;left:28px;right:202px;top:0;line-height:56px;font-weight:700;white-space:nowrap;color:#163575");
        tag = make(page, "div", "position:absolute;top:0;right:124px;line-height:56px;font-size:13px;color:#61749c");
        flip = make(layer, "button", "position:absolute;top:11px;right:20px;pointer-events:auto;cursor:pointer;border:1px solid #84a6e1;background:#f3f8ff;color:#1c51a2;border-radius:17px;padding:0 15px;line-height:31px;font-weight:700;font-size:14px;font-family:" + font);
        flip.type = "button";
        flip.addEventListener("click", () => { toggleList(false); originalMode = !originalMode; place(); });
        jump = make(page, "button", flip.style.cssText + ";right:119px;display:none");
        jump.type = "button";
        jump.addEventListener("click", () => toggleList(list.style.display === "none"));
        content = make(page, "div", "position:absolute;top:55px;bottom:12px;left:25px;right:14px;padding:10px 17px 8px 2px;border-top:1px solid #c8d6f3;" +
            "overflow-x:hidden;overflow-y:auto;overscroll-behavior:contain;overflow-wrap:anywhere;white-space:pre-wrap;line-height:1.64;font-size:16px;font-weight:500;font-variant-numeric:tabular-nums");
        content.tabIndex = 0;
        list = make(page, "div", "display:none;position:absolute;right:18px;top:51px;max-height:calc(100% - 83px);overflow-y:auto;max-width:calc(100% - 65px);width:456px;grid-template-columns:repeat(2,minmax(0,1fr));gap:4px;background:#fff;border:1px solid #b4caef;border-radius:12px;box-shadow:0 7px 22px #0b2a6626;padding:10px;overscroll-behavior:contain");
        list.setAttribute("role","navigation");
        content.addEventListener("pointerdown", () => toggleList(false));
        content.addEventListener("wheel", () => toggleList(false), {passive:true});
        page.addEventListener("keydown", event => {
            if (event.key === "Escape" && list.style.display !== "none") {
                event.stopPropagation();
                toggleList(false);
                jump.focus();
            }
        });
        make(layer,"style","", "div::-webkit-scrollbar{width:7px}div::-webkit-scrollbar-track{background:#e7eefb;border-radius:5px}div::-webkit-scrollbar-thumb{background:#80c8e9;border-radius:5px}button:hover,button:focus{background:#e5f2ff!important;border-color:#316bd2!important}");
    }
    function shortcut(text, anchor) {
        const item = make(list,"button","font:600 15px/1.5 "+font+";border:0;cursor:pointer;background:#f3f7ff;color:#274884;text-align:left;padding:8px 12px;border-radius:6px;overflow-wrap:anywhere",text);
        item.type = "button";
        item.addEventListener("click", () => {
            toggleList(false);
            content.focus({preventScroll:true});
            content.scrollTop = anchor ? Math.max(0,anchor.offsetTop - 9) : 0;
        });
    }
    function draw() {
        // A new selection may reuse the same embed or replace it entirely.
        // Re-read the current selection instead of trusting a click position.
        const selected = entries.filter(e => e.parent && e.el.classList.contains("is_show"));
        const item = selected.length === 1 && current() &&
            detail.querySelector("embed.outer_help_main_display") && selected[0];
        if (!item || !item.body) {
            displayed = null;
            if (root) root.style.display = "none";
            return;
        }
        if (displayed === item) return;
        if (!root) create();
        displayed = item;
        const duplicate = entries.some(e => e !== item && e.parent && e.title === item.title);
        const parent = duplicate && entries.find(e => !e.parent && e.name === item.parent);
        head.textContent = parent ? parent.title + "  /  " + item.title : item.title;
        tag.textContent = strings[2];
        toggleList(false);
        list.textContent = "";
        list.setAttribute("aria-label",strings[3]);
        jump.textContent = strings[3];
        const sections = [];
        content.textContent = "";
        content.setAttribute("aria-label",item.title);
        for (const line of item.body.split("\n")) {
            if (!line) continue;
            const major = line.startsWith("■ ");
            const minor = line.startsWith("◆ ");
            const note = line.startsWith("※");
            let style = "margin:0 0 7px";
            if (major) style = "font-size:18px;font-weight:700;color:" + blue + ";border-left:4px solid #57b4ef;padding-left:10px;margin:11px 0 6px";
            if (minor) style = "font-weight:700;color:#305994;margin:7px 0 3px";
            if (note) style = "color:#904364;background:#fff4f8;border-radius:6px;font-size:15px;line-height:1.6;padding:5px 10px;margin:6px 0";
            const split = minor ? line.indexOf("　") : -1;
            if (split > 2) {
                const row = make(content,"div","margin:0 0 8px");
                make(row,"strong","color:#305994",line.slice(2,split));
                row.appendChild(d.createTextNode(line.slice(split)));
                continue;
            }
            const block = make(content,"div",style,major || minor ? line.slice(2) : line);
            if (major) sections.push(block);
        }
        // Short pages don't need a second navigation control.
        const showList = sections.length > 1 && item.body.length > 400;
        tag.style.display = showList ? "none" : "block";
        jump.style.display = showList ? "block" : "none";
        head.style.right = showList ? "220px" : "202px";
        if (showList) {
            shortcut("↑  " + strings[4],null);
            for (const section of sections) shortcut(section.textContent,section);
        }
        content.scrollTop = 0;
        place();
    }
    function set(payload) {
        if (!current()) { clear(); return "stale"; }
        const keep = displayed;
        const scroll = content ? content.scrollTop : 0;
        if (observer) observer.disconnect();
        strings = payload.slice(1);
        let count = 0;
        for (const entry of entries) {
            const match = payload[0].find(row => row[0] === entry.parent && row[1] === entry.name);
            entry.body = match && match[3];
            entry.title = match ? match[2] : entry.name;
            entry.rendered = entry.original.replace(entry.name, () => entry.title);
            if (entry.node.data !== entry.rendered) entry.node.data = entry.rendered;
            if (entry.body) count++;
        }
        displayed = null;
        draw();
        if (keep && keep === displayed && content) content.scrollTop = scroll;
        if (!observer) {
            observer = new MutationObserver(changes => {
                // A new or edited navigation entry must be matched again by
                // the host. Never reuse the previous article during that gap.
                if (changes.some(r => nav.contains(r.target) && (r.type === "characterData" ||
                    r.type === "childList" && Array.from(r.addedNodes).some(n => n.textContent.trim()))))
                    dirty = true;
                draw();
            });
            d.defaultView.addEventListener("resize",place);
        }
        observer.observe(nav,{attributes:true,attributeFilter:["class"],subtree:true,childList:true,characterData:true});
        observer.observe(detail,{childList:true,subtree:true});
        return "ok "+count;
    }
    function clear() {
        if (observer) observer.disconnect();
        if (d.defaultView) d.defaultView.removeEventListener("resize",place);
        for (const entry of entries)
            if (entry.node.data === entry.rendered) entry.node.data = entry.original;
        if (root) root.remove();
        delete window[slot];
        return "off";
    }
    window[slot] = { menu, current, set, clear };
    return menu;
})()
