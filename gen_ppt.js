/* ShineBrowser 项目总结 PPT 生成脚本 */
const pptxgen = require("pptxgenjs");

const pres = new pptxgen();
pres.layout = "LAYOUT_16x9";
pres.author = "ShineBrowser";
pres.title = "ShineBrowser 项目总结";

// ============================================================
// SLIDE DIMENSIONS
// ============================================================
const SLIDE_W = 10;
const SLIDE_H = 5.625;
const MARGIN = 0.5;
const CONTENT_X = MARGIN;
const CONTENT_Y = MARGIN;
const CONTENT_W = SLIDE_W - 2 * MARGIN;
const CONTENT_H = SLIDE_H - 2 * MARGIN;
const CENTER_X = SLIDE_W / 2;
const CENTER_Y = SLIDE_H / 2;

// ============================================================
// 主题配色 (ShineBrowser 品牌色: 深蓝底 + 靛蓝/青色渐变)
// ============================================================
const C = {
    BG: "0F1117",
    CARD: "1A1D27",
    CARD2: "20242F",
    INDIGO: "6366F1",
    CYAN: "22D3EE",
    INK: "E8EAF0",
    MUTED: "9AA0B0",
    BORDER: "2A2D3A",
    OK: "34D399",
    WARN: "FBBF24",
    WHITE: "FFFFFF",
};

const TITLE_FONT = "SimSun";      // 衬线标题 (CJK)
const BODY_FONT = "Microsoft YaHei"; // 无衬线正文

// ============================================================
// 容器系统 (含文字溢出保护)
// ============================================================
function parseImageDimensions(path) {
    const m = path.match(/_(\d+)x(\d+)\.(png|jpg|jpeg|gif|webp)$/i);
    return m ? { width: +m[1], height: +m[2] } : null;
}
function calculateScaledImageOpts(opts) {
    const { path, w, h, x = 0, y = 0, ...rest } = opts;
    if (!path || !w || !h) return opts;
    const d = parseImageDimensions(path);
    if (!d) return opts;
    const ia = d.width / d.height, ta = w / h;
    let sw, sh, ox = 0, oy = 0;
    if (ia > ta) { sw = w; sh = w / ia; oy = (h - sh) / 2; }
    else { sh = h; sw = h * ia; ox = (w - sw) / 2; }
    return { path, x: x + ox, y: y + oy, w: sw, h: sh, ...rest };
}
function createVirtualNode(type, data, px = 0, py = 0) {
    const opts = data.opts || {};
    const node = { type, data, absX: px + (opts.x || 0), absY: py + (opts.y || 0), w: opts.w || 0, h: opts.h || 0, children: [] };
    node.addShape = function (st, o = {}) { const c = createVirtualNode("shape", { shapeType: st, opts: o }, node.absX, node.absY); node.children.push(c); return c; };
    node.addText = function (t, o = {}) {
        const so = { fit: "shrink", ...o };
        const c = createVirtualNode("text", { text: t, opts: so }, node.absX, node.absY); node.children.push(c); return c;
    };
    node.addImage = function (o = {}) { const so = calculateScaledImageOpts(o); const c = createVirtualNode("image", { opts: so }, node.absX, node.absY); node.children.push(c); return c; };
    node.addTable = function (td, o = {}) { const c = createVirtualNode("table", { tableData: td, opts: o }, node.absX, node.absY); node.children.push(c); return c; };
    return node;
}
function flattenNode(node, realSlide) {
    const ao = { ...node.data.opts, x: node.absX, y: node.absY };
    if (node.type === "shape") realSlide.addShape(node.data.shapeType, ao);
    else if (node.type === "text") realSlide.addText(node.data.text, ao);
    else if (node.type === "image") realSlide.addImage(ao);
    else if (node.type === "table") realSlide.addTable(node.data.tableData, ao);
    node.children.forEach(c => flattenNode(c, realSlide));
}
const orig = pres.addSlide.bind(pres);
pres.addSlide = function (opt) {
    const real = orig(opt);
    const v = {
        children: [], _real: real,
        set background(v) { real.background = v; }, get background() { return real.background; },
        addShape: function (st, o = {}) { const n = createVirtualNode("shape", { shapeType: st, opts: o }, 0, 0); this.children.push(n); return n; },
        addText: function (t, o = {}) { const so = { fit: "shrink", ...o }; const n = createVirtualNode("text", { text: t, opts: so }, 0, 0); this.children.push(n); return n; },
        addImage: function (o = {}) { const so = calculateScaledImageOpts(o); const n = createVirtualNode("image", { opts: so }, 0, 0); this.children.push(n); return n; },
        addTable: function (td, o = {}) { const n = createVirtualNode("table", { tableData: td, opts: o }, 0, 0); this.children.push(n); return n; },
        addChart: function (t, d, o = {}) { real.addChart(t, d, o); },
        render: function () { this.children.forEach(c => flattenNode(c, real)); }
    };
    return v;
};

// ============================================================
// 辅助函数
// ============================================================
function addBg(slide) {
    slide.background = { color: C.BG };
    // 顶部光晕
    slide.addShape(pres.shapes.RECTANGLE, {
        x: 0, y: 0, w: SLIDE_W, h: 0.18,
        fill: { color: C.INDIGO, transparency: 30 }, line: { color: C.INDIGO, width: 0 }
    });
}

function pageHeader(slide, num, title, kicker) {
    addBg(slide);
    // 页码标签
    const badge = slide.addShape(pres.shapes.RECTANGLE, {
        x: CONTENT_X, y: 0.3, w: 0.5, h: 0.28,
        fill: { color: C.INDIGO }, line: { type: "none" }, rectRadius: 0.06
    });
    badge.addText(String(num).padStart(2, "0"), { x: 0, y: 0, w: 0.5, h: 0.28, fontSize: 10, bold: true, color: C.WHITE, align: "center", valign: "middle", fontFace: BODY_FONT });

    slide.addText(title, {
        x: CONTENT_X + 0.62, y: 0.22, w: CONTENT_W - 0.62, h: 0.5,
        fontSize: 26, bold: true, color: C.INK, fontFace: TITLE_FONT, charSpacing: 1.5
    });
    if (kicker) {
        slide.addText(kicker, {
            x: CONTENT_X + 0.62, y: 0.72, w: CONTENT_W - 0.62, h: 0.3,
            fontSize: 12, color: C.MUTED, fontFace: BODY_FONT
        });
    }
}

function accentBar(slide, x, y, h, color = C.INDIGO) {
    slide.addShape(pres.shapes.RECTANGLE, {
        x, y, w: 0.06, h, fill: { color }, line: { type: "none" }
    });
}

// ============================================================
// Slide 1: 封面
// ============================================================
{
    const s = pres.addSlide();
    s.background = { color: C.BG };
    // 装饰光晕 (保持在幻灯片边界内)
    s.addShape(pres.shapes.OVAL, { x: 0, y: 0, w: 3.5, h: 3.5, fill: { color: C.INDIGO, transparency: 70 }, line: { type: "none" } });
    s.addShape(pres.shapes.OVAL, { x: 6.8, y: 0, w: 3.2, h: 3.2, fill: { color: C.CYAN, transparency: 80 }, line: { type: "none" } });
    s.addShape(pres.shapes.OVAL, { x: 2.8, y: 2.6, w: 4.5, h: 3.0, fill: { color: C.INDIGO, transparency: 85 }, line: { type: "none" } });

    // Logo 方块
    const logo = s.addShape(pres.shapes.RECTANGLE, {
        x: CENTER_X - 0.5, y: 1.1, w: 1.0, h: 1.0,
        fill: { color: C.INDIGO }, line: { type: "none" }, rectRadius: 0.22
    });
    logo.addText("✦", { x: 0, y: 0, w: 1.0, h: 1.0, fontSize: 44, color: C.WHITE, align: "center", valign: "middle", bold: true });

    s.addText("ShineBrowser", {
        x: 0, y: 2.3, w: SLIDE_W, h: 0.9,
        fontSize: 46, bold: true, color: C.INK, align: "center", fontFace: TITLE_FONT, charSpacing: 3
    });
    s.addText("轻量 · 可控 · 为效率而生", {
        x: 0, y: 3.15, w: SLIDE_W, h: 0.5,
        fontSize: 20, color: C.MUTED, align: "center", fontFace: TITLE_FONT
    });

    // 标签
    const tag = s.addShape(pres.shapes.RECTANGLE, {
        x: CENTER_X - 1.1, y: 3.85, w: 2.2, h: 0.34,
        fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.17
    });
    tag.addText("v1.0.0  ·  WPF + WebView2  ·  .NET 8", {
        x: 0, y: 0, w: 2.2, h: 0.34, fontSize: 11, color: C.MUTED, align: "center", valign: "middle", fontFace: BODY_FONT
    });

    s.addText("项目总结报告", {
        x: 0, y: 4.7, w: SLIDE_W, h: 0.35,
        fontSize: 13, color: C.MUTED, align: "center", fontFace: BODY_FONT
    });
    s.render();
}

// ============================================================
// Slide 2: 目录
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 2, "目录", "Table of Contents");

    const items = [
        ["01", "项目概览", "Project Overview"],
        ["02", "技术栈", "Tech Stack"],
        ["03", "核心架构", "Architecture"],
        ["04", "真标签系统", "Real Tab System"],
        ["05", "主题与安全模式", "Theme & Safe Mode"],
        ["06", "命令面板", "Command Palette"],
        ["07", "shine:// 协议", "Internal Protocol"],
        ["08", "系统终端", "System Terminal"],
        ["09", "插件系统", "Plugin System"],
        ["10", "About 页面", "About Page"],
    ];
    const cols = 2, rows = 5;
    const cw = (CONTENT_W - 0.3) / cols;
    const ch = 0.78;
    const startY = 1.15;
    items.forEach((it, i) => {
        const col = i % cols, row = Math.floor(i / cols);
        const x = CONTENT_X + col * (cw + 0.3);
        const y = startY + row * (ch + 0.12);
        const card = s.addShape(pres.shapes.RECTANGLE, {
            x, y, w: cw, h: ch, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1
        });
        card.addText(it[0], { x: 0.18, y: 0, w: 0.6, h: ch, fontSize: 22, bold: true, color: C.INDIGO, valign: "middle", fontFace: TITLE_FONT });
        card.addText(it[1], { x: 0.85, y: 0.1, w: cw - 1.0, h: 0.34, fontSize: 15, bold: true, color: C.INK, valign: "middle", fontFace: BODY_FONT });
        card.addText(it[2], { x: 0.85, y: 0.42, w: cw - 1.0, h: 0.28, fontSize: 10, color: C.MUTED, valign: "middle", fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 3: 项目概览
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 3, "项目概览", "一个基于 WPF + WebView2 的轻量桌面浏览器");

    // 左侧介绍
    accentBar(s, CONTENT_X, 1.1, 3.6, C.INDIGO);
    s.addText("ShineBrowser 是一款面向 Windows 平台的桌面浏览器，以\"轻量、可控、高效\"为设计理念。\n基于 WPF 构建原生 UI，使用 WebView2 (Chromium) 作为渲染内核，\n在保持现代网页兼容性的同时，提供细粒度的浏览器控制能力。", {
        x: CONTENT_X + 0.22, y: 1.15, w: 5.6, h: 1.8,
        fontSize: 13, color: C.INK, fontFace: BODY_FONT, lineSpacingMultiple: 1.4
    });
    s.addText("核心定位", {
        x: CONTENT_X + 0.22, y: 3.1, w: 5.6, h: 0.32,
        fontSize: 14, bold: true, color: C.CYAN, fontFace: BODY_FONT
    });
    s.addText("· 不追求功能堆砌，专注核心浏览体验\n· 提供 shine:// 内部协议与命令面板，操作高效\n· 插件化与可定制，适合个人开发者与极客用户", {
        x: CONTENT_X + 0.22, y: 3.45, w: 5.6, h: 1.2,
        fontSize: 12, color: C.MUTED, fontFace: BODY_FONT, lineSpacingMultiple: 1.5
    });

    // 右侧数据卡片
    const stats = [
        ["2,986", "源码行数"],
        ["10", "shine:// 路由"],
        ["13+", "命令面板项"],
        ["8", "终端命令"],
    ];
    stats.forEach((st, i) => {
        const x = CONTENT_X + 6.0;
        const y = 1.1 + i * 1.05;
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y, w: 3.5, h: 0.9, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1 });
        card.addText(st[0], { x: 0.2, y: 0.05, w: 1.5, h: 0.8, fontSize: 30, bold: true, color: C.CYAN, valign: "middle", fontFace: TITLE_FONT });
        card.addText(st[1], { x: 1.7, y: 0, w: 1.7, h: 0.9, fontSize: 13, color: C.MUTED, valign: "middle", fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 4: 技术栈
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 4, "技术栈", "Tech Stack");

    const layers = [
        { name: "渲染层", color: C.INDIGO, items: ["WebView2 1.0.2478.35", "Chromium 内核", "NavigateToString 注入"] },
        { name: "应用层", color: C.CYAN, items: ["WPF (.NET 8)", "C# 2,114 行", "XAML 声明式 UI"] },
        { name: "通信层", color: C.OK, items: ["chrome.webview.postMessage", "命名管道 IPC", "JSON 命令协议"] },
        { name: "数据层", color: C.WARN, items: ["%APPDATA% 持久化", "settings.json", "restart_session.txt"] },
    ];
    const cw = (CONTENT_W - 0.45) / 4;
    layers.forEach((l, i) => {
        const x = CONTENT_X + i * (cw + 0.15);
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y: 1.15, w: cw, h: 3.9, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.12 });
        // 顶部色条
        card.addShape(pres.shapes.RECTANGLE, { x: 0, y: 0, w: cw, h: 0.08, fill: { color: l.color }, line: { type: "none" } });
        card.addText(l.name, { x: 0.2, y: 0.25, w: cw - 0.4, h: 0.4, fontSize: 16, bold: true, color: C.INK, fontFace: TITLE_FONT });
        l.items.forEach((it, j) => {
            card.addText("▸ " + it, { x: 0.25, y: 0.85 + j * 0.55, w: cw - 0.5, h: 0.45, fontSize: 11.5, color: C.MUTED, fontFace: BODY_FONT });
        });
    });
    s.render();
}

// ============================================================
// Slide 5: 核心架构 (图)
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 5, "核心架构", "Core Architecture");

    // 中间主框: WebView2 标签
    const webview = s.addShape(pres.shapes.RECTANGLE, {
        x: CONTENT_X + 2.7, y: 1.6, w: 4.6, h: 1.1,
        fill: { color: C.INDIGO, transparency: 15 }, line: { color: C.INDIGO, width: 1.5 }, rectRadius: 0.12
    });
    webview.addText("WebView2 (Chromium 内核)", { x: 0, y: 0.15, w: 4.6, h: 0.4, fontSize: 15, bold: true, color: C.WHITE, align: "center", fontFace: TITLE_FONT });
    webview.addText("每个标签独立实例 · 真标签隔离", { x: 0, y: 0.55, w: 4.6, h: 0.35, fontSize: 11, color: C.CYAN, align: "center", fontFace: BODY_FONT });

    // 左侧: WPF 宿主
    const wpf = s.addShape(pres.shapes.RECTANGLE, {
        x: CONTENT_X, y: 1.6, w: 2.4, h: 1.1, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1
    });
    wpf.addText("WPF 宿主", { x: 0, y: 0.18, w: 2.4, h: 0.4, fontSize: 14, bold: true, color: C.INK, align: "center", fontFace: TITLE_FONT });
    wpf.addText("UI / 标签栏 / 地址栏", { x: 0, y: 0.6, w: 2.4, h: 0.35, fontSize: 10.5, color: C.MUTED, align: "center", fontFace: BODY_FONT });

    // 右侧: shine:// 内部页
    const proto = s.addShape(pres.shapes.RECTANGLE, {
        x: CONTENT_X + 7.6, y: 1.6, w: 1.9, h: 1.1, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1
    });
    proto.addText("shine://", { x: 0, y: 0.18, w: 1.9, h: 0.4, fontSize: 14, bold: true, color: C.CYAN, align: "center", fontFace: TITLE_FONT });
    proto.addText("内部页面协议", { x: 0, y: 0.6, w: 1.9, h: 0.35, fontSize: 10.5, color: C.MUTED, align: "center", fontFace: BODY_FONT });

    // 连接线
    s.addShape(pres.shapes.LINE, { x: CONTENT_X + 2.4, y: 2.15, w: 0.3, h: 0, line: { color: C.MUTED, width: 1.5 } });
    s.addShape(pres.shapes.LINE, { x: CONTENT_X + 7.3, y: 2.15, w: 0.3, h: 0, line: { color: C.MUTED, width: 1.5 } });

    // 下方三模块
    const bottom = [
        { t: "命令面板", d: "Ctrl+K 浮层窗口", c: C.INDIGO },
        { t: "系统终端", d: "命名管道 IPC", c: C.CYAN },
        { t: "插件系统", d: "JS 注入隔离", c: C.OK },
    ];
    bottom.forEach((b, i) => {
        const x = CONTENT_X + i * 3.15 + 0.25;
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y: 3.4, w: 2.9, h: 1.2, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1 });
        card.addShape(pres.shapes.OVAL, { x: 0.18, y: 0.32, w: 0.5, h: 0.5, fill: { color: b.c, transparency: 20 }, line: { type: "none" } });
        card.addText(b.t, { x: 0.8, y: 0.2, w: 2.0, h: 0.4, fontSize: 14, bold: true, color: C.INK, fontFace: TITLE_FONT });
        card.addText(b.d, { x: 0.8, y: 0.62, w: 2.0, h: 0.35, fontSize: 11, color: C.MUTED, fontFace: BODY_FONT });
    });
    // WebView2 → 下方模块的连线
    s.addShape(pres.shapes.LINE, { x: CONTENT_X + 3.5, y: 2.7, w: 0, h: 0.7, line: { color: C.MUTED, width: 1 } });
    s.addShape(pres.shapes.LINE, { x: CONTENT_X + 3.5, y: 3.4, w: 3.8, h: 0, line: { color: C.MUTED, width: 1 } });
    [1.7, 4.85, 8.0].forEach((cx) => {
        s.addShape(pres.shapes.LINE, { x: CONTENT_X + cx, y: 3.4, w: 0, h: 0, line: { color: C.MUTED, width: 1 } });
    });

    s.addText("JS ↔ C# 通信: chrome.webview.postMessage → WebMessageReceived", {
        x: CONTENT_X, y: 4.85, w: CONTENT_W, h: 0.3, fontSize: 11, color: C.CYAN, align: "center", italic: true, fontFace: BODY_FONT
    });
    s.render();
}

// ============================================================
// Slide 6: 真标签系统
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 6, "真标签系统", "Real Tab System — 每标签独立 WebView2 实例");

    accentBar(s, CONTENT_X, 1.1, 3.7, C.CYAN);
    s.addText("与传统共享进程的浏览器不同，ShineBrowser 的每个标签都拥有独立的 WebView2 实例，\n实现真正的标签级隔离。", {
        x: CONTENT_X + 0.22, y: 1.15, w: CONTENT_W - 0.3, h: 0.75,
        fontSize: 13, color: C.INK, fontFace: BODY_FONT, lineSpacingMultiple: 1.4
    });

    const feats = [
        ["独立实例", "每个标签一个 WebView2，互不干扰，单标签崩溃不影响其他标签"],
        ["崩溃自动恢复", "ProcessFailed 事件监听，崩溃后自动重建该标签并恢复 URL"],
        ["会话恢复", "重启前保存所有标签 URL，启动时按序恢复"],
        ["标签管理", "新建 / 切换 / 关闭 / 列表选择，状态机完整"],
    ];
    feats.forEach((f, i) => {
        const col = i % 2, row = Math.floor(i / 2);
        const x = CONTENT_X + 0.22 + col * 4.75;
        const y = 2.15 + row * 1.35;
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y, w: 4.5, h: 1.15, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1 });
        card.addShape(pres.shapes.OVAL, { x: 0.2, y: 0.35, w: 0.45, h: 0.45, fill: { color: C.CYAN, transparency: 25 }, line: { type: "none" } });
        card.addText(f[0], { x: 0.8, y: 0.18, w: 3.55, h: 0.4, fontSize: 14, bold: true, color: C.INK, fontFace: BODY_FONT });
        card.addText(f[1], { x: 0.8, y: 0.58, w: 3.55, h: 0.5, fontSize: 11, color: C.MUTED, fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 7: 主题与安全模式
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 7, "主题切换 & 安全模式", "Theme & Safe Mode");

    // 左: 主题
    const left = s.addShape(pres.shapes.RECTANGLE, { x: CONTENT_X, y: 1.15, w: 4.5, h: 3.7, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.12 });
    left.addShape(pres.shapes.RECTANGLE, { x: 0, y: 0, w: 4.5, h: 0.08, fill: { color: C.INDIGO }, line: { type: "none" } });
    left.addText("深色 / 浅色主题", { x: 0.25, y: 0.25, w: 4.0, h: 0.4, fontSize: 16, bold: true, color: C.INK, fontFace: TITLE_FONT });
    left.addText([
        { text: "• 运行时替换 SolidColorBrush 资源\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 网页强制暗色需进程级参数，切换时自动重启\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 重启前写入 restart_session.txt\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 启动时读取并按序恢复所有标签\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 用户设置持久化到 settings.json", options: { color: C.MUTED, fontSize: 11.5 } },
    ], { x: 0.25, y: 0.8, w: 4.0, h: 2.7, fontFace: BODY_FONT });

    // 右: 安全模式
    const right = s.addShape(pres.shapes.RECTANGLE, { x: CONTENT_X + 5.0, y: 1.15, w: 4.5, h: 3.7, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.12 });
    right.addShape(pres.shapes.RECTANGLE, { x: 0, y: 0, w: 4.5, h: 0.08, fill: { color: C.OK }, line: { type: "none" } });
    right.addText("安全模式", { x: 0.25, y: 0.25, w: 4.0, h: 0.4, fontSize: 16, bold: true, color: C.INK, fontFace: TITLE_FONT });
    right.addText([
        { text: "• 域名白名单: 仅允许 .com / .cn\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 搜索强制走 Bing\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• NavigationStarting 阶段拦截\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 拦截页展示 SafeModeHtml\n", options: { color: C.MUTED, fontSize: 11.5 } },
        { text: "• 通过 shine://safe / UNSAFE 切换", options: { color: C.MUTED, fontSize: 11.5 } },
    ], { x: 0.25, y: 0.8, w: 4.0, h: 2.7, fontFace: BODY_FONT });

    s.render();
}

// ============================================================
// Slide 8: 命令面板
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 8, "命令面板 (Ctrl+K)", "Command Palette — 全局快捷操作");

    accentBar(s, CONTENT_X, 1.1, 3.7, C.INDIGO);
    s.addText("解决 WebView2 原生子窗口遮挡 WPF 元素的问题，\n采用独立透明浮层窗口 (PaletteOverlayWindow) 作为命令面板。", {
        x: CONTENT_X + 0.22, y: 1.15, w: 5.3, h: 0.85,
        fontSize: 12.5, color: C.INK, fontFace: BODY_FONT, lineSpacingMultiple: 1.4
    });

    const feat = [
        "快捷键 Ctrl+K 全局呼出",
        "模糊搜索 (拼音 + 英文关键词)",
        "13+ 静态命令 + 终端命令透传",
        "键盘 ↑↓ 选择，回车执行",
        "点击遮罩 / 失焦自动关闭",
        "主题跟随浏览器深浅色",
    ];
    feat.forEach((f, i) => {
        s.addText("✓  " + f, {
            x: CONTENT_X + 0.22, y: 2.15 + i * 0.42, w: 5.3, h: 0.35,
            fontSize: 12, color: C.CYAN, fontFace: BODY_FONT
        });
    });

    // 右侧模拟面板
    const mock = s.addShape(pres.shapes.RECTANGLE, {
        x: CONTENT_X + 5.8, y: 1.15, w: 3.7, h: 3.7, fill: { color: "20242F" }, line: { color: C.INDIGO, width: 1 }, rectRadius: 0.12
    });
    mock.addShape(pres.shapes.RECTANGLE, { x: 0.2, y: 0.2, w: 3.3, h: 0.45, fill: { color: C.BG }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.06 });
    mock.addText("dark", { x: 0.35, y: 0.28, w: 3.0, h: 0.3, fontSize: 13, color: C.MUTED, fontFace: BODY_FONT });
    const items = [
        ["🌙", "切换为深色模式", "dark light theme"],
        ["🛡", "开启安全模式", "safe"],
        ["⌂", "打开主页", "shine://home"],
        ["⌨", "打开系统终端", "terminal"],
        ["✦", "关于 / 控制台", "shine://about"],
    ];
    items.forEach((it, i) => {
        const sel = i === 0;
        mock.addShape(pres.shapes.RECTANGLE, {
            x: 0.2, y: 0.8 + i * 0.52, w: 3.3, h: 0.46,
            fill: { color: sel ? C.INDIGO : C.CARD },
            line: { type: "none" }, rectRadius: 0.05
        });
        mock.addText(it[0], { x: 0.35, y: 0.82 + i * 0.52, w: 0.4, h: 0.42, fontSize: 13, color: sel ? C.WHITE : C.INK, valign: "middle", fontFace: BODY_FONT });
        mock.addText(it[1], { x: 0.8, y: 0.82 + i * 0.52, w: 1.8, h: 0.42, fontSize: 11.5, color: sel ? C.WHITE : C.INK, valign: "middle", fontFace: BODY_FONT });
        mock.addText(it[2], { x: 2.6, y: 0.82 + i * 0.52, w: 0.85, h: 0.42, fontSize: 9, color: sel ? C.CYAN : C.MUTED, valign: "middle", align: "right", fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 9: shine:// 协议
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 9, "shine:// 协议", "Internal Protocol — 浏览器内部页面与命令");

    const routes = [
        ["shine://home", "主页 (Bing)"],
        ["shine://settings", "设置窗口"],
        ["shine://game", "Canvas 跑酷游戏"],
        ["shine://plugins", "插件管理页"],
        ["shine://chrome", "内核版本信息"],
        ["shine://about", "关于 / 控制台页"],
        ["shine://terminal", "系统终端 (独立窗口)"],
        ["shine://safe", "开启安全模式"],
        ["shine://dev", "开发者模式 (密码)"],
    ];
    const rows = Math.ceil(routes.length / 2);
    routes.forEach((r, i) => {
        const col = i % 2, row = Math.floor(i / 2);
        const x = CONTENT_X + col * 4.75;
        const y = 1.15 + row * 0.78;
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y, w: 4.55, h: 0.65, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.08 });
        card.addShape(pres.shapes.RECTANGLE, { x: 0, y: 0, w: 0.06, h: 0.65, fill: { color: C.CYAN }, line: { type: "none" } });
        card.addText(r[0], { x: 0.25, y: 0.12, w: 2.0, h: 0.4, fontSize: 12.5, bold: true, color: C.CYAN, valign: "middle", fontFace: BODY_FONT });
        card.addText(r[1], { x: 2.3, y: 0.12, w: 2.1, h: 0.4, fontSize: 11.5, color: C.MUTED, valign: "middle", fontFace: BODY_FONT });
    });

    s.addText("NavigateToUrl 统一分发 · 内部页面通过 NavigateToString 注入 HTML", {
        x: CONTENT_X, y: 5.0, w: CONTENT_W, h: 0.3, fontSize: 11, color: C.MUTED, align: "center", italic: true, fontFace: BODY_FONT
    });
    s.render();
}

// ============================================================
// Slide 10: 系统终端
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 10, "系统终端", "System Terminal — 命名管道 IPC");

    // 左: 机制
    accentBar(s, CONTENT_X, 1.1, 3.7, C.CYAN);
    s.addText("独立 PowerShell 窗口，通过命名管道 (ShineTerminal) 与浏览器进程双向通信。", {
        x: CONTENT_X + 0.22, y: 1.15, w: 4.8, h: 0.6,
        fontSize: 12.5, color: C.INK, fontFace: BODY_FONT
    });
    const mech = [
        "运行时写入 terminal.ps1 (UTF-8 BOM)",
        "命名管道服务器一次连接处理一条命令",
        "浏览器端 HandleTerminalCommandAsync 执行",
        "UTF-8 BOM 解决 PowerShell 5.1 中文乱码",
    ];
    mech.forEach((m, i) => {
        s.addText("▸ " + m, {
            x: CONTENT_X + 0.22, y: 1.9 + i * 0.4, w: 4.8, h: 0.36,
            fontSize: 11.5, color: C.MUTED, fontFace: BODY_FONT
        });
    });

    // 右: 命令表
    const cmds = [
        ["CREAT WEB 'URL'", "新标签打开网页"],
        ["DEL WEB 'URL'", "关闭匹配标签"],
        ["KILL ID <N>", "按 ID 关闭标签"],
        ["SAFE / UNSAFE", "开关安全模式"],
        ["PS", "列出标签与内存"],
        ["HELP / CLEAR", "帮助 / 清屏"],
    ];
    const tbl = s.addShape(pres.shapes.RECTANGLE, { x: CONTENT_X + 5.3, y: 1.15, w: 4.2, h: 3.7, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1 });
    tbl.addText("终端命令", { x: 0.2, y: 0.15, w: 3.8, h: 0.35, fontSize: 14, bold: true, color: C.INK, fontFace: TITLE_FONT });
    cmds.forEach((c, i) => {
        const y = 0.65 + i * 0.5;
        tbl.addShape(pres.shapes.RECTANGLE, { x: 0.2, y, w: 3.8, h: 0.42, fill: { color: C.BG }, line: { type: "none" }, rectRadius: 0.05 });
        tbl.addText(c[0], { x: 0.3, y: y + 0.05, w: 1.9, h: 0.32, fontSize: 10.5, bold: true, color: C.CYAN, valign: "middle", fontFace: "Consolas" });
        tbl.addText(c[1], { x: 2.2, y: y + 0.05, w: 1.7, h: 0.32, fontSize: 10.5, color: C.MUTED, valign: "middle", fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 11: 插件系统
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 11, "插件系统", "Plugin System — 注入式扩展");

    accentBar(s, CONTENT_X, 1.1, 3.7, C.OK);
    s.addText("通过 manifest.json 声明插件，支持内联 JS 或外部 content.js，\n在 DOMContentLoaded 后注入到每个页面。", {
        x: CONTENT_X + 0.22, y: 1.15, w: CONTENT_W - 0.3, h: 0.75,
        fontSize: 12.5, color: C.INK, fontFace: BODY_FONT, lineSpacingMultiple: 1.4
    });

    const feats = [
        { t: "目录结构", d: "%APPDATA%\\OrwtreeApps\\Shine\\plugins\\<name>\\manifest.json" },
        { t: "脚本注入", d: "InjectScript 支持内联 JS 字符串或外部 .js 文件名" },
        { t: "独立隔离", d: "每个插件独立 try/catch，单插件报错不影响其他" },
        { t: "启用/禁用", d: "DisabledPlugins 集合持久化，设置页可切换" },
        { t: "示例插件", d: "TestPlugin 橙色横幅 / ClockPlugin 右下角时钟" },
        { t: "管理页面", d: "shine://plugins 列出所有插件及状态" },
    ];
    feats.forEach((f, i) => {
        const col = i % 3, row = Math.floor(i / 3);
        const x = CONTENT_X + 0.22 + col * 3.15;
        const y = 2.1 + row * 1.35;
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y, w: 2.95, h: 1.15, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1 });
        card.addShape(pres.shapes.RECTANGLE, { x: 0, y: 0, w: 0.06, h: 1.15, fill: { color: C.OK }, line: { type: "none" } });
        card.addText(f.t, { x: 0.22, y: 0.15, w: 2.65, h: 0.35, fontSize: 13, bold: true, color: C.INK, fontFace: BODY_FONT });
        card.addText(f.d, { x: 0.22, y: 0.52, w: 2.65, h: 0.55, fontSize: 10.5, color: C.MUTED, fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 12: About 页面
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 12, "About 页面", "shine://about — 双模式控制台");

    accentBar(s, CONTENT_X, 1.1, 3.7, C.INDIGO);
    s.addText("12 个功能卡片的控制台页面，自动检测运行环境并切换行为。", {
        x: CONTENT_X + 0.22, y: 1.15, w: CONTENT_W - 0.3, h: 0.4,
        fontSize: 12.5, color: C.INK, fontFace: BODY_FONT
    });

    // 左: ShineBrowser 模式
    const shine = s.addShape(pres.shapes.RECTANGLE, { x: CONTENT_X + 0.22, y: 1.7, w: 4.4, h: 3.1, fill: { color: C.CARD }, line: { color: C.OK, width: 1 }, rectRadius: 0.12 });
    shine.addShape(pres.shapes.OVAL, { x: 0.2, y: 0.2, w: 0.22, h: 0.22, fill: { color: C.OK }, line: { type: "none" } });
    shine.addText("ShineBrowser 内", { x: 0.5, y: 0.15, w: 3.7, h: 0.32, fontSize: 14, bold: true, color: C.OK, fontFace: BODY_FONT });
    shine.addText([
        { text: "• 检测 chrome.webview 存在\n", options: { color: C.MUTED, fontSize: 11 } },
        { text: "• postMessage({cmd}) 调用真实功能\n", options: { color: C.MUTED, fontSize: 11 } },
        { text: "• C# 端 DispatchAboutCommand 分发\n", options: { color: C.MUTED, fontSize: 11 } },
        { text: "• 终端 / 安全模式 / 主题等全部可用", options: { color: C.MUTED, fontSize: 11 } },
    ], { x: 0.25, y: 0.6, w: 4.0, h: 2.3, fontFace: BODY_FONT });

    // 右: 普通浏览器模式
    const demo = s.addShape(pres.shapes.RECTANGLE, { x: CONTENT_X + 4.82, y: 1.7, w: 4.4, h: 3.1, fill: { color: C.CARD }, line: { color: C.WARN, width: 1 }, rectRadius: 0.12 });
    demo.addShape(pres.shapes.OVAL, { x: 0.2, y: 0.2, w: 0.22, h: 0.22, fill: { color: C.WARN }, line: { type: "none" } });
    demo.addText("普通浏览器", { x: 0.5, y: 0.15, w: 3.7, h: 0.32, fontSize: 14, bold: true, color: C.WARN, fontFace: BODY_FONT });
    demo.addText([
        { text: "• 点击按钮 alert 提示用 ShineBrowser 打开\n", options: { color: C.MUTED, fontSize: 11 } },
        { text: "• 同时进入演示模式\n", options: { color: C.MUTED, fontSize: 11 } },
        { text: "• 页面内模拟终端/面板/主题等效果\n", options: { color: C.MUTED, fontSize: 11 } },
        { text: "• 让普通用户也能\"体验\"功能", options: { color: C.MUTED, fontSize: 11 } },
    ], { x: 0.25, y: 0.6, w: 4.0, h: 2.3, fontFace: BODY_FONT });

    s.render();
}

// ============================================================
// Slide 13: 工程亮点
// ============================================================
{
    const s = pres.addSlide();
    pageHeader(s, 13, "工程亮点", "Engineering Highlights");

    const highlights = [
        ["真标签隔离", "每标签独立 WebView2 实例，崩溃互不影响，自动恢复"],
        ["JS ↔ C# 桥", "chrome.webview.postMessage 统一通信，Ctrl+K 与 about 页共用"],
        ["进程级暗色", "网页强制暗色需重启，通过会话文件平滑恢复"],
        ["命名管道终端", "独立 PowerShell + UTF-8 BOM，解决中文编码问题"],
        ["插件容错", "单插件 try/catch 隔离，注入失败不拖垮全局"],
        ["浮层命令面板", "独立透明窗口绕过 WebView2 HWND 遮挡问题"],
    ];
    highlights.forEach((h, i) => {
        const col = i % 2, row = Math.floor(i / 2);
        const x = CONTENT_X + col * 4.75;
        const y = 1.15 + row * 1.3;
        const card = s.addShape(pres.shapes.RECTANGLE, { x, y, w: 4.55, h: 1.1, fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.1 });
        card.addShape(pres.shapes.RECTANGLE, { x: 0, y: 0, w: 0.06, h: 1.1, fill: { color: C.INDIGO }, line: { type: "none" } });
        card.addText(h[0], { x: 0.22, y: 0.15, w: 4.2, h: 0.38, fontSize: 14, bold: true, color: C.CYAN, fontFace: BODY_FONT });
        card.addText(h[1], { x: 0.22, y: 0.55, w: 4.2, h: 0.5, fontSize: 11.5, color: C.MUTED, fontFace: BODY_FONT });
    });
    s.render();
}

// ============================================================
// Slide 14: 封底
// ============================================================
{
    const s = pres.addSlide();
    s.background = { color: C.BG };
    s.addShape(pres.shapes.OVAL, { x: 0, y: 1.5, w: 4, h: 4, fill: { color: C.INDIGO, transparency: 75 }, line: { type: "none" } });
    s.addShape(pres.shapes.OVAL, { x: 6.2, y: 0, w: 3.8, h: 3.8, fill: { color: C.CYAN, transparency: 82 }, line: { type: "none" } });

    s.addText("Thanks", {
        x: 0, y: 1.6, w: SLIDE_W, h: 1.2,
        fontSize: 64, bold: true, color: C.INK, align: "center", fontFace: TITLE_FONT, charSpacing: 4
    });
    s.addText("感谢观看", {
        x: 0, y: 2.75, w: SLIDE_W, h: 0.5,
        fontSize: 22, color: C.MUTED, align: "center", fontFace: TITLE_FONT
    });

    const tag = s.addShape(pres.shapes.RECTANGLE, {
        x: CENTER_X - 1.4, y: 3.7, w: 2.8, h: 0.36,
        fill: { color: C.CARD }, line: { color: C.BORDER, width: 0.5 }, rectRadius: 0.18
    });
    tag.addText("github.com/OrwtreeStudio/ShineBrowser", {
        x: 0, y: 0, w: 2.8, h: 0.36, fontSize: 11, color: C.CYAN, align: "center", valign: "middle", fontFace: BODY_FONT
    });

    s.addText("ShineBrowser  ·  WPF + WebView2", {
        x: 0, y: 4.9, w: SLIDE_W, h: 0.3,
        fontSize: 11, color: C.MUTED, align: "center", fontFace: BODY_FONT
    });
    s.render();
}

// ============================================================
// 输出
// ============================================================
pres.writeFile({ fileName: "ShineBrowser_项目总结.pptx" }).then(() => {
    console.log("PPT 生成完成: ShineBrowser_项目总结.pptx");
}).catch(err => {
    console.error("生成失败:", err);
    process.exit(1);
});
