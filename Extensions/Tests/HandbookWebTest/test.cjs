"use strict";
// npm install --no-save --ignore-scripts jsdom@26.1.0
// node test.cjs
const fs = require("node:fs");
const path = require("node:path");
const { strict: assert } = require("node:assert");
const { JSDOM } = require("jsdom");
const src = fs.readFileSync(path.join(__dirname, "../../Handbook.js"), "utf8");

async function test() {
    const { window } = new JSDOM('<iframe class="main_block_front"></iframe>', { runScripts:"outside-only" });
    const frame = window.document.querySelector("iframe");
    const d = frame.contentDocument;
    assert.equal(window.eval(src+" || 'loading'"), "loading", "an unrelated document is left alone");
    const elements = [
        ["星騎士", "星骑士", "使用药剂"],
        ["装備", "装备", "使用魔法锤"]
    ];
    const nav = elements.map(([jp],i) => '<div><div> '+jp+' </div></div><nav><ul><li><a href="#'+i+
        '" class="'+(i ? "" : "is_show")+'">LV強化</a></li></ul></nav>').join("");
    d.body.innerHTML='<div class="navi_help_inner"><div class="navi_help_inner_list">'+nav+
        '<nav><ul><li><a>未収録</a></li></ul></nav></div></div>'+
        '<div class="outer_help_main help_detail"><embed class="outer_help_main_display"></div>';
    d.querySelector(".help_detail").getBoundingClientRect=()=>({left:338,top:6,width:761,height:486});
    const original=d.body.innerHTML;
    const getMenu=()=>JSON.parse(window.eval(src));
    const menu=getMenu();
    assert.deepEqual(menu,[["","星騎士"],["星騎士","LV強化"],["","装備"],["装備","LV強化"],["装備","未収録"]]);
    const api=window[Symbol.for("TSKHook.handbook.1")];
    const tick=()=>new Promise(resolve=>setImmediate(resolve));
    const items=Array.from(d.querySelectorAll("nav a"));
    const choose=async i=>{
        for (const a of items) a.classList.remove("is_show");
        if (items[i]) items[i].classList.add("is_show");
        await tick();
    };
    const book=elements.flatMap(([jp,zh,body])=>[["",jp,zh,null],[jp,"LV強化","提升等级",body]]);
    const apply=()=>api.set([book,"日文原文","中文说明","本地译文","本篇目录","回到开头"]);
    assert.equal(apply(),"ok 2");
    const root=d.body.lastElementChild;
    const shadow=root.shadowRoot;
    const body=shadow.querySelector("[tabindex]");
    const button=Array.from(shadow.querySelectorAll("button")).find(b => b.textContent==="日文原文");
    assert.equal(items[0].textContent,"提升等级");
    assert.equal(items[0].getAttribute("href"),"#0");
    assert.equal(body.textContent,"使用药剂");
    assert(shadow.textContent.includes("星骑士  /  提升等级"));
    assert.equal(items[2].textContent,"未収録");
    assert.deepEqual(getMenu(),menu,"second installation sees the original labels");
    body.scrollTop=42;
    button.click();
    assert.equal(shadow.querySelector("section").style.display,"none");
    assert.equal(button.textContent,"中文说明");
    button.click();
    assert.equal(body.scrollTop,42,"switching to the original article preserves position");
    await choose(1);
    assert.equal(body.textContent,"使用魔法锤");
    assert(shadow.textContent.includes("装备  /  提升等级"));
    assert.equal(body.scrollTop,0);
    body.scrollTop=24;
    book[3][3]="■ 说明\n<img src=x>\n※ 注意";
    apply();
    assert.equal(body.scrollTop,24);
    assert(!shadow.querySelector("img"));
    assert(body.textContent.includes("<img src=x>"),"dictionary payloads cannot add markup");
    book[3][3]="■ 甲\n◆ 关键词　释义\n"+"内文".repeat(200)+"\n■ 乙\n结尾";
    apply();
    const list=shadow.querySelector('[role="navigation"]');
    const jump=shadow.querySelector('[aria-expanded]');
    assert.equal(jump.textContent,"本篇目录");
    assert.equal(body.querySelector("strong").textContent,"关键词");
    assert.equal(list.children.length,3);
    jump.click();
    assert.equal(list.style.display,"grid");
    assert.equal(list.lastChild.textContent,"乙");
    const anchor=Array.from(body.children).find(el=>el.textContent==="乙");
    Object.defineProperty(anchor,"offsetTop",{value:580});
    list.lastChild.click();
    assert.equal(body.scrollTop,571);
    assert.equal(list.style.display,"none");
    jump.click();
    list.firstChild.click();
    assert.equal(body.scrollTop,0);
    jump.click();
    button.click(); button.click();
    assert.equal(list.style.display,"none");
    await choose(2);
    assert.equal(root.style.display,"none","unknown article gets the original page");
    await choose(0);
    assert.equal(root.style.display,"block");
    items[1].classList.add("is_show");
    await tick();
    assert.equal(root.style.display,"none","multiple selections never inherit a title");
    await choose(0);
    api.clear();
    items[1].className="";
    items[2].removeAttribute("class");
    assert.equal(d.body.innerHTML,original,"cleanup restores the page");
    getMenu();
    const next=window[Symbol.for("TSKHook.handbook.1")];
    next.set([book,"日文原文","中文说明","本地译文","本篇目录","回到开头"]);
    items[0].firstChild.data="更新";
    await tick();
    assert.equal(d.body.lastElementChild.style.display,"none","stale text is hidden immediately");
    assert.equal(next.current(),false);
    next.clear();
    assert.equal(items[0].textContent,"更新","later game edits survive cleanup");
    getMenu();
    const refreshed=window[Symbol.for("TSKHook.handbook.1")];
    refreshed.set([book,"日文原文","中文说明","本地译文","本篇目录","回到开头"]);
    const link=d.createElement("a");
    link.textContent="新規";
    items[0].parentNode.appendChild(link);
    await tick();
    assert.equal(refreshed.current(),false,"new topics invalidate the menu");
    refreshed.clear();
    window.close();
    console.log("PASS: handbook selection, rollback, reload, unknown topics, input isolation and text safety");
}
test().catch(e=>{console.error(e);process.exitCode=1;});
