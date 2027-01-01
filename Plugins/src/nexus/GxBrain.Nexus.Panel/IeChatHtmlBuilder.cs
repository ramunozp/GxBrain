using System.Text;

namespace GxBrain.Nexus.Panel
{
    internal static class IeChatHtmlBuilder
    {
        public static string Build(string modelsJson, string version = "")
        {
            var s = new StringBuilder();

            // ── CSS ──────────────────────────────────────────────────────────
            s.Append("<!DOCTYPE html><html><head><meta charset='utf-8'><meta http-equiv='X-UA-Compatible' content='IE=edge'><style>");
            s.Append("html,body{background:#1e1e2e;color:#cdd6f4;font-family:'Segoe UI',sans-serif;margin:0;padding:0;height:100%;overflow:hidden}");
            s.Append("*{box-sizing:border-box}");
            // Foco visible igual para todos los controles. :focus y no :focus-visible: IE11 no lo conoce y descarta la regla.
            s.Append("button:focus,select:focus,input:focus,textarea:focus,a:focus,.agent-collapse-summary:focus{outline:2px solid #cdd6f4}");
            s.Append("#mBox:focus,#nsBox:focus{outline:none}");

            // Toolbar
            s.Append("#toolbar{padding:6px 8px;border-bottom:1px solid #313244;background:#181825;overflow:hidden}");
            // Toolbar en una sola fila (tabla: robusta en el WebBrowser IE11): punto | modelo (ancho libre) | pensamiento | botones
            s.Append("#tbTbl{width:100%;border-collapse:collapse}");
            s.Append("#tbTbl td{vertical-align:middle;padding:0}");
            s.Append("#tbTbl .tbDot{width:14px}");
            s.Append("#tbTbl .tbMdl{width:100%;padding-right:6px}");
            s.Append("#tbTbl .tbRsn{padding-right:2px}");
            s.Append("#tbTbl .tbBtns{white-space:nowrap}");
            s.Append("#tbTbl .tbBtn{float:none;padding:4px 8px}");
            s.Append("#dot{display:block;width:8px;height:8px;border-radius:50%;background:#a6e3a1;margin:0 6px 0 0}");
            s.Append("#mdl,#reasoningLvl{background:#313244;color:#cdd6f4;border:1px solid #45475a;padding:4px 6px;border-radius:4px;font-size:12px;height:26px}");
            s.Append("#mdl{width:100%;min-width:80px}");
            s.Append("#reasoningLvl{width:auto}");
            s.Append("#mdl optgroup,#mdlAgent optgroup{color:#89b4fa;font-style:normal;font-weight:bold}");
            s.Append("#mdl option,#mdlAgent option{color:#cdd6f4;font-weight:normal}");
            s.Append("#mdlRetry{float:none;margin:4px 0 0 0}");
            s.Append(".tbBtn{float:right;background:#313244;color:#cdd6f4;border:1px solid #45475a;padding:4px 9px;border-radius:4px;cursor:pointer;font-size:12px;margin-left:4px}");
            s.Append(".tbBtn:hover{background:#45475a}");

            // Stats
            s.Append("#stats{padding:2px 10px;background:#11111b;border-bottom:1px solid #181825;font-size:11px;font-family:Consolas,monospace;color:#9399b2;height:20px;overflow:hidden}");
            s.Append(".stat{float:right;margin-left:14px}");

            // Scrollbars — pedido explícito del usuario (2026-07-19): TODAS las barras de scroll (vertical
            // Y horizontal) del panel deben verse con el mismo estilo oscuro del chat, no la barra gris
            // default del control. Antes solo #hist tenía estilo propio (y solo vertical) —
            // las burbujas de código (.a .bbl pre) y tablas con scroll horizontal quedaban con la barra
            // nativa, que desentonaba. Regla genérica para CUALQUIER elemento con scroll (Firefox: scrollbar-
            // width/color; Chromium: ::-webkit-scrollbar) — cubre horizontal y vertical por igual,
            // sin tener que repetir la regla por cada contenedor scrolleable presente o futuro.
            s.Append("*{scrollbar-width:thin;scrollbar-color:#45475a #1e1e2e}");
            s.Append("*::-webkit-scrollbar{width:10px;height:10px}");
            s.Append("*::-webkit-scrollbar-track{background:#1e1e2e}");
            s.Append("*::-webkit-scrollbar-thumb{background:#45475a;border-radius:5px;border:2px solid #1e1e2e}");
            s.Append("*::-webkit-scrollbar-thumb:hover{background:#585b70}");
            s.Append("*::-webkit-scrollbar-corner{background:#1e1e2e}");

            // History area
            s.Append("#hist{position:absolute;top:62px;bottom:52px;left:0;right:0;overflow-y:auto;padding:12px;z-index:1}");

            // Messages
            s.Append(".msg{margin-bottom:10px;overflow:hidden}");
            s.Append(".lbl{font-size:11px;font-weight:700;letter-spacing:.5px;text-transform:uppercase;margin-bottom:4px}");
            s.Append(".u .lbl{color:#89b4fa}.a .lbl{color:#a6e3a1}");
            s.Append(".bbl{position:relative;padding:8px 12px;border-radius:8px;font-size:13px;line-height:1.5;word-break:break-word}");
            s.Append(".bbl .bbl-cp{position:absolute;top:8px;right:8px;background:#313244;border:none;border-left:1px solid #45475a;border-bottom:1px solid #45475a;color:#a6adc8;border-radius:0 8px 0 4px;padding:3px 7px;cursor:pointer;font-size:14px;line-height:1.3}");
            s.Append(".bbl .bbl-cp:hover{color:#cdd6f4;background:#45475a}");
            s.Append(".u .bbl{background:#1d3461;border:1px solid rgba(137,180,250,.27);white-space:pre-wrap}");
            s.Append(".a .bbl{background:#181825;border:1px solid #313244;overflow-x:auto}");
            s.Append(".a .bbl p{margin:0 0 8px;line-height:1.6}.a .bbl p:last-child{margin-bottom:0}");
            s.Append(".a .bbl strong{color:#cba6f7;font-weight:700}.a .bbl em{color:#f5c2e7}");
            s.Append(".a .bbl code{background:#313244;color:#a6e3a1;padding:1px 5px;border-radius:4px;font-family:Consolas,monospace;font-size:12px}");
            s.Append(".a .bbl pre{background:#11111b;border:1px solid #313244;border-radius:6px;padding:10px 12px;overflow-x:auto;margin:8px 0}");
            s.Append(".a .bbl pre code{background:none;padding:0;color:#cdd6f4;font-size:12px;line-height:1.5}");
            s.Append(".pre-wrap{position:relative}.cp-btn{position:absolute;top:4px;right:4px;background:#313244;border:1px solid #45475a;color:#a6adc8;border-radius:3px;padding:2px 5px;cursor:pointer;font-size:11px}");
            // Botones de copiar: ocultos con opacity (no display:none) para que se puedan alcanzar con Tab.
            s.Append(".cp-btn,.bbl .bbl-cp,.pr-card .card-cp{opacity:0}.pre-wrap:hover .cp-btn,.bbl:hover .bbl-cp,.pr-card:hover .card-cp,.cp-btn:focus,.bbl .bbl-cp:focus,.pr-card .card-cp:focus{opacity:1}");

            // Tables
            s.Append(".a .bbl table{border-collapse:collapse;width:100%;margin:8px 0;font-size:12px}");
            s.Append(".a .bbl th,.a .bbl td{border:1px solid #45475a;padding:6px 10px;text-align:left}");
            s.Append(".a .bbl th{background:#313244;color:#cba6f7;font-weight:700}");
            s.Append(".a .bbl td{background:#11111b}");
            s.Append(".a .bbl tr:nth-child(even) td{background:#181825}");

            // Details / tree view
            s.Append(".a .bbl details{margin:2px 0}");
            s.Append(".a .bbl details>summary{cursor:pointer;color:#89b4fa;font-size:13px;padding:2px 0}");
            s.Append(".a .bbl details>summary:hover{color:#b4befe}");
            s.Append(".a .bbl details ul{list-style:none;padding-left:18px;margin:2px 0;border-left:1px solid rgba(69,71,90,.6)}");
            s.Append(".a .bbl details li{font-size:12px;padding:1px 0;color:#cdd6f4}");

            // Tarjetas de agente colapsadas (ver PostAgentMessageCollapsed en GxBrainCoordinator.Agents.cs).
            // Toggle manual por JS (toggleAgentCollapse más abajo), NO <details>/<summary> nativo — el
            // motor real de este panel (control WebBrowser embebido, IE11) no lo soporta, verificado
            // contra fuentes reales antes de asumirlo (2026-07-22).
            s.Append(".agent-collapse{margin:2px 0}");
            s.Append(".agent-collapse-summary{cursor:pointer;color:#9399b2;font-size:12px;padding:2px 0;-webkit-user-select:none;user-select:none}");
            s.Append(".agent-collapse-summary:hover{color:#cdd6f4}");
            s.Append(".agent-collapse-arrow{display:inline-block;-ms-transition:-ms-transform .15s ease;transition:transform .15s ease}");
            s.Append(".agent-collapse.open .agent-collapse-arrow{-ms-transform:rotate(90deg);transform:rotate(90deg)}");
            s.Append(".agent-collapse-detail{display:none;padding:4px 0 2px 14px;color:#cdd6f4;font-size:13px}");
            s.Append(".agent-collapse.open .agent-collapse-detail{display:block}");

            // Plan
            s.Append(".pr{margin-top:8px}");
            s.Append(".pr-hdr{font-size:11px;color:#9399b2;font-weight:700;letter-spacing:.5px;text-transform:uppercase}");
            s.Append(".pr-card{position:relative;background:#11111b;border:1px solid #313244;border-radius:6px;padding:8px 10px;margin-top:4px}");
            s.Append(".pr-card .card-cp{position:absolute;top:4px;right:4px;background:#313244;border:none;border-left:1px solid #45475a;border-bottom:1px solid #45475a;color:#a6adc8;border-radius:0 6px 0 4px;padding:2px 5px;cursor:pointer;font-size:11px;line-height:1.3}");
            s.Append(".pr-card .card-cp:hover{color:#cdd6f4;background:#45475a}");
            s.Append(".pr-card-t{font-size:12px;font-weight:700;color:#89b4fa;margin-bottom:2px}");
            s.Append(".pr-card-p{font-size:11px;color:#a6adc8;line-height:1.4}");
            s.Append(".pr-btns{margin-top:6px}");
            s.Append(".pcf{background:#89b4fa;color:#1e1e2e;border:none;padding:5px 14px;border-radius:5px;cursor:pointer;font-size:12px;font-weight:bold;margin-right:6px}");
            s.Append(".pcl{background:transparent;color:#9399b2;border:1px solid #45475a;padding:5px 14px;border-radius:5px;cursor:pointer;font-size:12px}");
            s.Append(".phase-plan{margin-top:8px;border:1px solid #45475a;border-radius:6px;overflow:hidden}");
            s.Append(".phase-plan-hdr{background:#313244;padding:6px 10px;font-size:11px;color:#cba6f7;font-weight:700;letter-spacing:.5px;text-transform:uppercase}");
            s.Append(".phase-row{padding:5px 10px;border-bottom:1px solid #313244;font-size:12px;line-height:1.5}");
            s.Append(".phase-row:last-of-type{border-bottom:none}");
            s.Append(".phase-num{display:inline-block;background:#45475a;color:#cdd6f4;border-radius:3px;padding:1px 5px;margin-right:6px;font-size:11px;font-weight:700}");
            s.Append(".phase-obj{color:#89b4fa;margin-right:4px}");
            s.Append(".phase-scope{color:#a6e3a1;font-size:11px;display:block;margin-top:2px}");
            s.Append(".phase-btns{padding:6px 10px;background:#1e1e2e}");

            // Thinking
            s.Append(".thinking{display:none;padding:6px 12px;color:#9399b2;font-size:11px}");
            s.Append(".thinking.vis{display:block}");
            s.Append(".dot-ie{display:inline-block;width:6px;height:6px;border-radius:50%;background:#cba6f7;margin-left:3px;opacity:0.2}");
            s.Append(".prog-track{display:none;height:5px;background:#313244;border-radius:3px;margin-top:5px;overflow:hidden}");
            s.Append(".prog-track.vis{display:block}");
            s.Append(".prog-fill{height:100%;width:0%;background:#cba6f7;transition:width .25s ease}");

            // Input
            s.Append("#inparea{position:absolute;bottom:0;left:0;right:0;padding:8px;border-top:1px solid #313244;background:#181825;overflow:hidden}");
            s.Append("#txt{float:left;width:70%;background:#313244;color:#cdd6f4;border:1px solid #45475a;padding:7px 10px;border-radius:6px;font-family:inherit;font-size:13px;resize:none;height:36px;line-height:1.4}");
            s.Append("#txt:focus{border-color:#89b4fa}");
            s.Append("#send{float:right;width:28%;background:#89b4fa;color:#1e1e2e;border:none;padding:7px;border-radius:6px;cursor:pointer;font-weight:bold;font-size:13px;height:36px}");
            s.Append("#send:disabled{background:#45475a;color:#cdd6f4;cursor:default}");

            // Version
            s.Append("#gxver{position:fixed;bottom:60px;right:24px;font-size:11px;color:rgba(180,185,200,0.22);font-family:Consolas,monospace;pointer-events:none;z-index:0}");

            // Settings modal overlay
            s.Append("#mOverlay{display:none;position:fixed;top:0;left:0;right:0;bottom:0;background:rgba(0,0,0,.5);z-index:100}");
            s.Append("#mOverlay.open{display:block}");
            // Bug real, reproducido: sin max-height/overflow, el modal crecía más allá de la pantalla a
            // medida que se agregaban secciones (API keys, tono, timeout, exclusiones...) — sin scroll,
            // los botones de abajo (Cerrar, Guardar de cada sección) quedaban fuera de la vista, inaccesibles.
            s.Append("#mBox{background:#1e1e2e;border:1px solid #45475a;border-radius:10px;padding:18px;width:380px;margin:60px auto 0;max-height:calc(100vh - 80px);overflow-y:auto}");
            s.Append("#mBox h2{font-size:13px;font-weight:700;color:#cdd6f4;margin-bottom:12px}");
            s.Append(".mSection{margin:0 0 12px;padding-bottom:12px;border-bottom:1px solid #313244}");
            s.Append(".mSection:last-child{border-bottom:none;margin-bottom:0}");
            s.Append(".mSection label{font-size:12px;font-weight:700;color:#cdd6f4;display:block;margin-bottom:6px}");
            s.Append(".mInput{width:100%;background:#313244;color:#cdd6f4;border:1px solid #45475a;padding:5px 7px;border-radius:4px;font-size:12px;margin-bottom:6px}");
            s.Append(".mBtn{background:#45475a;color:#cdd6f4;border:1px solid #45475a;padding:5px 12px;border-radius:4px;cursor:pointer;font-size:12px}");
            s.Append(".mBtn:hover{background:#585b70}");
            s.Append("#mClose{width:100%;margin-top:12px;background:#45475a;color:#cdd6f4;border:none;border-radius:6px;padding:7px;cursor:pointer;font-size:12px}");

            // Welcome
            s.Append("#welcomeScreen{position:absolute;top:0;bottom:0;left:0;right:0;display:-ms-flexbox;display:flex;-ms-flex-align:center;align-items:center;-ms-flex-pack:center;justify-content:center;overflow:hidden}");
            s.Append("#logoWrap{display:-ms-inline-flexbox;display:inline-flex;-ms-flex-direction:column;flex-direction:column;-ms-transform-origin:center center;transform-origin:center center;max-width:100%;padding:0 20px}");
            s.Append(".ascii-logo{font-family:'JetBrains Mono','Fira Code','Courier New',monospace;font-size:14px;line-height:1.0;font-weight:bold;white-space:pre;margin:0;padding:0;display:block}");
            s.Append(".c-open{color:rgb(140,160,145)}.c-code{color:rgb(57,255,20)}");

            // Welcome gate
            s.Append("#ctxGate{position:absolute;top:70%;left:0;right:0;text-align:center;z-index:50}");
            s.Append("#ctxGate.hidden{display:none}");
            s.Append("#ctxNews{font-size:12px;color:#a6adc8;margin-bottom:10px}");
            s.Append("#startChatBtn{padding:10px 22px;border:none;border-radius:8px;background:#45475a;color:#cdd6f4;font-size:13px;font-weight:700;cursor:not-allowed}");
            s.Append("#startChatBtn.ready{background:#89b4fa;color:#1e1e2e;cursor:pointer}");

            // Avisos dinámicos (video nuevo / actualización disponible) — ocultos hasta que llegue
            // al menos un aviso vía SendToJs (type='notice').
            // position:relative + z-index explícito: sin esto, #welcomeScreen (position:absolute,
            // top:0/bottom:0/left:0/right:0, SIN background) queda apilado ARRIBA de este div aunque
            // venga después en el HTML — es transparente, así que el texto del aviso se veía igual,
            // pero los clicks los recibía la caja invisible de #welcomeScreen, nunca el <a> real de
            // aquí abajo (bug real, reportado: el aviso aparecía pero el click no hacía nada).
            s.Append("#noticesArea{display:none;text-align:center;padding:4px 12px 8px;position:relative;z-index:10}");
            s.Append("#noticesArea .lnk{display:block;margin:2px auto}");

            // Footer de agentes autónomos (Opción 3): barra compacta entre el chat y el input.
            // Colapsado: "●● 2 agentes activos ▸" con dots animados.
            // Expandido: lista de agentes con estado, click en ▴ o fuera colapsa.
            // Nunca bloquea el input — el usuario puede seguir escribiendo.
            s.Append("#agentFooter{position:absolute;bottom:52px;left:0;right:0;background:#1e1e2e;border-top:1px solid #313244;border-bottom:1px solid #313244;z-index:10;display:none}");
            s.Append("#agentFooter.vis{display:block}");
            s.Append("#agentFooterSummary{display:block;width:100%;margin:0;border:none;background:transparent;text-align:left;font-family:inherit;padding:4px 12px;cursor:pointer;font-size:11px;color:#a6adc8;min-height:24px}");
            s.Append("#agentFooterSummary:hover{background:#252536}");
            s.Append("#agentFooterSummary:focus{outline:none;box-shadow:inset 0 0 0 2px #cdd6f4}");
            s.Append("#agentFooterDots{display:inline-block;margin-right:5px}");
            s.Append("#agentFooterDots .ad{display:inline-block;vertical-align:middle;margin-right:3px;width:5px;height:5px;border-radius:50%;background:#a6e3a1;opacity:0.3}");
            s.Append("#agentFooterArrow{float:right;font-size:11px;color:#9399b2;transition:transform .2s}");
            s.Append("#agentFooter.open #agentFooterArrow{transform:rotate(180deg)}");
            s.Append("#agentFooterDetail{display:none;padding:0 12px 6px;max-height:180px;overflow-y:auto;font-size:11px}");
            s.Append("#agentFooter.open #agentFooterDetail{display:block}");
            s.Append(".agentRow{display:flex;align-items:center;padding:3px 0;color:#cdd6f4;gap:6px;border-top:1px solid #252537}");
            s.Append(".agentRow:first-child{border-top:none}");
            s.Append(".agentRow .arIcon{font-size:12px;width:16px;text-align:center;flex-shrink:0}");
            s.Append(".agentRow .arName{font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}");
            s.Append(".agentRow .arObj{color:#89b4fa;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}");
            s.Append(".agentRow .arTime{color:#9399b2;margin-left:auto;white-space:nowrap;flex-shrink:0}");
            s.Append(".agentRow.done .arIcon{color:#a6e3a1}.agentRow.done .arTime{color:#a6e3a1}");
            s.Append(".agentRow.wait{color:#9399b2}.agentRow.wait .arIcon{color:#f9e2af}");

            // Disclaimer overlay
            s.Append("#discOverlay{display:none;position:fixed;top:0;left:0;right:0;bottom:0;background:rgba(0,0,0,.6);z-index:200}");
            s.Append("#discOverlay.open{display:block}");
            s.Append("#discBox{background:#1e1e2e;border:1px solid #f38ba8;border-radius:10px;padding:20px;width:380px;margin:100px auto 0}");
            s.Append("#discBox h3{font-size:13px;font-weight:700;color:#f38ba8;margin-bottom:10px}");
            s.Append("#discBox p{font-size:12px;color:#cdd6f4;line-height:1.5;margin-bottom:8px}");
            s.Append(".discBtn{width:100%;margin-top:8px;padding:8px;border:none;border-radius:6px;cursor:pointer;font-size:12px;font-weight:bold}");
            s.Append(".discOk{background:#f38ba8;color:#1e1e2e}.discCancel{background:#45475a;color:#cdd6f4}");
            s.Append("#nsOverlay{display:none;position:fixed;top:0;left:0;right:0;bottom:0;background:rgba(0,0,0,.6);z-index:200}");
            s.Append("#nsOverlay.open{display:block}");
            s.Append("#nsBox{background:#1e1e2e;border:1px solid #45475a;border-radius:10px;padding:20px;width:320px;max-width:92%;margin:100px auto 0}");
            s.Append("#nsBox h3{font-size:13px;font-weight:700;color:#cdd6f4;margin:0 0 10px}");
            s.Append("#nsBox p{font-size:12px;color:#cdd6f4;line-height:1.5;margin:0 0 8px}");
            s.Append(".nsOk{background:#89b4fa;color:#1e1e2e}");

            // Progress
            s.Append("#kbProgress{display:none;position:fixed;bottom:16px;right:16px;background:rgba(24,24,37,.9);border:1px solid #45475a;border-radius:8px;padding:10px 14px;z-index:300;min-width:240px;max-width:360px}");
            s.Append("#kbProgress.vis{display:block}");
            s.Append("#kbProgress .pmsg{font-size:12px;color:#cdd6f4}");
            // Login con GitHub: tarjeta a pantalla completa mientras no hay sesión + chip de cuenta en la barra de stats.
            // Sin flex/grid ni transform: el WebBrowser IE11 es el motor (centrado con tabla/margen automático).
            s.Append("#loginOverlay{display:block;position:fixed;top:0;left:0;right:0;bottom:0;background:#1e1e2e;z-index:1000;overflow:auto}");
            s.Append("#loginCard{width:300px;max-width:92%;margin:60px auto 0;background:#181825;border:1px solid #45475a;border-radius:10px;padding:20px;text-align:center}");
            s.Append("#loginCard h3{margin:0 0 10px;font-size:15px;color:#cdd6f4}");
            s.Append("#loginCard p{margin:0 0 12px;font-size:12px;color:#a6adc8;line-height:1.5}");
            s.Append(".loginBtn{display:block;width:100%;margin-top:8px;padding:9px;border:none;border-radius:6px;background:#89b4fa;color:#1e1e2e;font-size:13px;font-weight:700;cursor:pointer}");
            s.Append(".loginBtn.sec{background:#45475a;color:#cdd6f4}");
            s.Append(".loginBtn[disabled]{background:#45475a;color:#cdd6f4;cursor:not-allowed}");
            s.Append("#loginCode{margin:6px 0 10px;padding:10px;background:#11111b;border:1px dashed #89b4fa;border-radius:6px;font-family:Consolas,monospace;font-size:26px;font-weight:700;letter-spacing:3px;color:#a6e3a1}");
            s.Append("#loginCard p#loginNotice{margin:12px 0 0;font-size:11px;color:#f9e2af}");
            s.Append("#loginMsg{margin-top:10px;font-size:11px;color:#f38ba8}");
            s.Append("#loginWaitTxt{margin-top:10px;font-size:11px;color:#a6adc8}");
            s.Append("#acct{float:left;white-space:nowrap}");
            s.Append("#acct img{width:16px;height:16px;border-radius:50%;vertical-align:middle;margin-right:5px}");
            s.Append(".lnk{background:none;border:none;padding:0;font-family:inherit;font-size:11px;color:#89b4fa;cursor:pointer}#acct .lnk{margin-left:8px}");
            s.Append(".lnk:hover{text-decoration:underline}");
            s.Append(GxBrainBlockHtml.Css);
            s.Append("</style></head><body bgcolor='#1e1e2e'>");

            // ── HTML ──────────────────────────────────────────────────────────
            s.Append("<div id='toolbar'>");
            s.Append("<table id='tbTbl'><tr>");
            s.Append("<td class='tbDot'><span id='dot'></span></td>");
            s.Append("<td class='tbMdl'><select id='mdl' title='Modelo del chat' aria-label='Modelo del chat' onchange='onMdlChange(this.value)'><option id='mdlLoadingOpt' value=''>Cargando modelos...</option></select></td>");
            s.Append("<td class='tbRsn'><select id='reasoningLvl' title='Nivel de razonamiento del modelo al responder' aria-label='Nivel de razonamiento' onchange='onReasoningChange(this.value)'>" +
                "<option value='none'>Sin pensar</option>" +
                "<option value='low'>Pensar: bajo</option>" +
                "<option value='medium' selected>Pensar: medio</option>" +
                "<option value='high'>Pensar: alto</option>" +
                "</select></td>");
            s.Append("<td class='tbBtns'><button id='cfgBtn' class='tbBtn' title='Configuraci&#243;n' aria-label='Configuraci&#243;n' onclick='openCfg()'>&#9881;</button>");
            s.Append("<button id='sessionBtn' class='tbBtn' title='Nueva sesi&#243;n' aria-label='Nueva sesi&#243;n' onclick='askNewSess()'>+</button></td>");
            s.Append("</tr></table>");
            s.Append("</div>");

            s.Append("<div id='stats'><span id='acct' style='display:none'><img id='acctAvatar' alt='' onerror=\"this.style.display='none'\"/><span id='acctName'></span><button type='button' id='acctLogout' class='lnk' onclick='doLogout()'>Cerrar sesi&#243;n</button></span><span class='stat'>&uarr; <span id='stIn'>0</span></span><span class='stat'>&darr; <span id='stOut'>0</span></span><span class='stat'>$<span id='stCost'>0.0000</span></span></div>");

            s.Append("<div id='welcomeScreen'><div id='logoWrap'>");
            s.Append("<div style='font-size:11px;color:#ffffff;font-family:sans-serif;letter-spacing:1px;line-height:1.4;text-align:left;margin-bottom:-10px;'>powered by</div>");
            s.Append("<pre class='ascii-logo'>");
			s.Append("<span class='c-open'>                             </span>  <span class='c-code'>                     █        </span>\n");
            s.Append("<span class='c-open'>██████  ██████  ██████ █████ </span>  <span class='c-code'>██████  ██████  ██████  ██████</span>\n");
            s.Append("<span class='c-open'>█    █  █    █  █    █ █    █</span>  <span class='c-code'>█       █    █  █    █  █    █</span>\n");
            s.Append("<span class='c-open'>█    █  █    █  ██████ █    █</span>  <span class='c-code'>█       █    █  █    █  ██████</span>\n");
            s.Append("<span class='c-open'>█    █  █    █  █      █    █</span>  <span class='c-code'>█       █    █  █    █  █     </span>\n");
            s.Append("<span class='c-open'>██████  ██████  ██████ █    █</span>  <span class='c-code'>██████  ██████  ██████  ██████</span>\n");
            s.Append("<span class='c-open'>        █                    </span>");
            s.Append("</pre>");
            s.Append("<div style='font-size:11px;color:#ffffff;font-family:sans-serif;letter-spacing:1px;line-height:1.4;text-align:right;margin-top:-12px;'>by RAMP</div>");
            s.Append("</div></div>");

            s.Append("<div id='noticesArea'></div>");
            s.Append("<div id='agentFooter'><button type='button' id='agentFooterSummary' aria-expanded='false' aria-controls='agentFooterDetail' onclick='toggleAgentFooter()'><span id='agentFooterArrow' aria-hidden='true'>&#9650;</span><span id='agentFooterDots'></span><span id='agentFooterText'></span></button><div id='agentFooterDetail'></div></div>");

            s.Append("<div id='hist' role='log' aria-live='polite'>");
            s.Append("<div class='thinking' id='thinkBubble'><span id='thinkText'>GxBrain est&#225; pensando...</span><span class='dot-ie' id='dot1'></span><span class='dot-ie' id='dot2'></span><span class='dot-ie' id='dot3'></span><div class='prog-track' id='progTrack'><div class='prog-fill' id='progFill'></div></div></div>");
            s.Append("</div>");
            s.Append("<div id='gxver'>&#129504; GxBrain " + version + "</div>");

            s.Append("<div id='ctxGate'>");
            s.Append("<div id='ctxNews' role='status'>Preparando el contexto de la KB…</div>");
            s.Append("<button id='startChatBtn' disabled onclick='startChat()'>Generando contexto…</button>");
            s.Append("</div>");

            s.Append("<div id='inparea' style='display:none'>");
            s.Append("<textarea id='txt' aria-label='Mensaje para GxBrain' placeholder='Escribe tu solicitud GeneXus...' onkeydown='hk(event)'></textarea>");
            s.Append("<button id='send' onclick='snd()'>Enviar</button>");
            s.Append("</div>");

            s.Append("");

            // Settings modal
            s.Append("<div id='mOverlay' onclick='if(event.target===this)closeCfg()'><div id='mBox' role='dialog' aria-modal='true' aria-labelledby='configTitle' tabindex='-1'>");
            s.Append("<h2 id='configTitle'>&#9881; Configuraci&#243;n</h2>");

            s.Append("<div class='mSection'><label id='apiKeyChatLbl' for='chatApiKey'>API Key — Chat</label>");
            s.Append("<div id='chatKeyLabel' style='font-size:11px;color:#89b4fa;font-weight:700;margin-bottom:3px'>anthropic</div>");
            s.Append("<div id='chatKeyStatus' style='font-size:11px;margin-bottom:4px'></div>");
            s.Append("<input type='password' id='chatApiKey' class='mInput' placeholder='API key...'/>");
            s.Append("<button id='saveChatKeyBtn' class='mBtn' onclick='saveKeyForChat()' style='font-size:11px;padding:4px 8px'>Guardar</button></div>");

            s.Append("<div class='mSection'><label id='agentModelLbl' for='mdlAgent'>Modelo del Agente (debe ser un modelo r&#225;pido)</label>"); // valor inicial; applyPanelLabels lo pisa con PanelLabels.agentModel según idioma
            s.Append("<select id='mdlAgent' aria-describedby='agentDescTxt' class='mInput' onchange='onAgentMdlChange(this.value)'><option id='mdlAgentLoadingOpt' value=''>Cargando...</option></select>");
            s.Append("<div id='agentDescTxt' style='font-size:11px;color:#9399b2;margin-bottom:4px'>Ejecuta acciones sobre la KB</div>");
            s.Append("<div id='agentKeyLabel' style='font-size:11px;color:#a6e3a1;font-weight:700;margin-bottom:3px'>anthropic</div>");
            s.Append("<div id='agentKeyStatus' style='font-size:11px;margin-bottom:4px'></div>");
            s.Append("<input type='password' id='agentApiKey' aria-label='API Key del agente' class='mInput' placeholder='API key...'/>");
            s.Append("<button id='saveAgentKeyBtn' class='mBtn' onclick='saveKeyForAgent()' style='font-size:11px;padding:4px 8px'>Guardar</button></div>");

            s.Append("<div class='mSection'><label id='responseToneLbl' for='mdlTone'>Tono de Respuesta</label>");
            s.Append("<select id='mdlTone' onchange='onToneChange(this.value)' class='mInput'><option value='default'>Normal</option></select>");
            s.Append("<div style='margin-bottom:6px'><span id='languageLbl' style='font-size:11px;color:#9399b2'>Idioma:</span> <select id='mdlLang' aria-labelledby='languageLbl' onchange='onLangChange(this.value)' class='mInput' style='width:auto'><option value='es'>Espa&#241;ol</option><option value='en'>English</option><option value='pt'>Portugu&#234;s</option></select></div>");
            s.Append("<div id='tonePreview' style='font-size:11px;color:#a6adc8;font-style:italic;background:#11111b;padding:6px 8px;border-radius:4px;min-height:20px'></div></div>");

            s.Append("<div class='mSection'><label><span id='readOnlyLbl'>Solo Lectura</span> <input type='checkbox' id='chkReadonly' aria-describedby='readOnlyDescTxt' onchange='onReadonlyChange(this.checked)' style='margin-left:8px'></label>");
            s.Append("<div id='readOnlyDescTxt' style='font-size:11px;color:#9399b2;margin-top:4px'>Desactivar permite escritura en KB</div></div>");

            s.Append("<div class='mSection'><label id='maxRespTimeLbl' for='cfgTimeout'>Tiempo m&#225;x. respuesta (seg)</label>");
            s.Append("<input type='number' id='cfgTimeout' min='10' max='9999' value='300' onchange='onTimeoutChange(this.value)' class='mInput'></div>");

            s.Append("<div class='mSection'><label id='excludeFuncLbl' for='cfgDocsExcluded'>Excluir del reporte funcional</label>");
            s.Append("<input type='text' id='cfgDocsExcluded' aria-describedby='excludeDescTxt' placeholder='NombreObjeto1, NombreObjeto2...' onchange='onDocsExcludedChange(this.value)' class='mInput'>");
            s.Append("<div id='excludeDescTxt' style='font-size:11px;color:#9399b2;margin-top:4px'>Nombres de objetos separados por coma — GAM, m&#243;dulo Control y Logs_Save/Logs_Session ya se excluyen siempre</div></div>");

            s.Append("<button id='mClose' onclick='closeCfg()'>Cerrar</button></div></div>");

            // Disclaimer modal
            s.Append("<div id='discOverlay'><div id='discBox' role='dialog' aria-modal='true' aria-labelledby='discTitleTxt'>");
            s.Append("<h3 id='discTitleTxt'>&#9888; Advertencia — Solo Lectura</h3>");
            s.Append("<p id='discP1Txt'>Al desactivar el modo solo lectura, GxBrain podr&#225; escribir directamente en la KB. Los cambios no se pueden deshacer autom&#225;ticamente.</p>");
            s.Append("<p><strong id='discP2Txt'>El autor del plugin no se hace responsable por da&#241;os o p&#233;rdida de datos.</strong></p>");
            s.Append("<p id='discP3Txt'>&#191;Confirmas que entiendes los riesgos?</p>");
            s.Append("<button id='discAcceptBtn' class='discBtn discOk' onclick='discConfirm()'>Acepto los riesgos</button>");
            s.Append("<button id='discCancelBtn' class='discBtn discCancel' onclick='discCancel()' style='margin-top:4px'>Cancelar</button>");
            s.Append("</div></div>");

            // Confirmación de "Nueva sesión". En el propio HTML y no con confirm(): el WebBrowser puede suprimir los diálogos nativos.
            s.Append("<div id='nsOverlay' onclick='if(event.target===this)closeNewSess()'><div id='nsBox' role='dialog' aria-modal='true' aria-labelledby='nsTitle' aria-describedby='nsTxt'>");
            s.Append("<h3 id='nsTitle'>&#191;Empezar una nueva sesi&#243;n?</h3>");
            s.Append("<p id='nsTxt'>Se limpia el chat y se descarta el plan pendiente. Si hay fases en curso, se revierten.</p>");
            s.Append("<button id='nsOkBtn' class='discBtn nsOk' onclick='confirmNewSess()'>Nueva sesi&#243;n</button>");
            s.Append("<button id='nsCancelBtn' class='discBtn discCancel' onclick='closeNewSess()'>Cancelar</button>");
            s.Append("</div></div>");

            // KB Progress
            s.Append("<div id='kbProgress' role='status'><span class='pmsg'></span></div>");

            // Login con GitHub (device flow). Visible hasta que el host confirma la sesión (mensaje loginState).
            s.Append("<div id='loginOverlay'><div id='loginCard'>");
            s.Append("<h3>&#129504; GxBrain</h3>");
            s.Append("<div id='loginChecking'><p>Verificando sesi&#243;n&hellip;</p></div>");
            s.Append("<div id='loginStart' style='display:none'>");
            s.Append("<p>Para usar GxBrain inicia sesi&#243;n con tu cuenta de GitHub. Se hace una sola vez en este equipo.</p>");
            s.Append("<button id='loginBtn' class='loginBtn' onclick='doLoginStart()'>Inicia sesi&#243;n con GitHub</button>");
            s.Append("</div>");
            s.Append("<div id='loginWait' style='display:none'>");
            s.Append("<p>Abre GitHub e ingresa este c&#243;digo:</p>");
            s.Append("<div id='loginCode'></div>");
            s.Append("<button id='loginCopyBtn' class='loginBtn sec' onclick='doLoginCopy()'>Copiar c&#243;digo</button>");
            s.Append("<button id='loginOpenBtn' class='loginBtn' onclick='doLoginOpen()'>Abrir GitHub</button>");
            s.Append("<div id='loginWaitTxt'>Esperando autorizaci&#243;n&hellip;</div>");
            s.Append("</div>");
            s.Append("<p id='loginNotice'>Al iniciar sesi&#243;n, tu usuario de GitHub aparece en la lista p&#250;blica de usuarios de GxBrain.</p>");
            s.Append("<div id='loginMsg' role='alert'></div>");
            s.Append("</div></div>");

            // ── JS ──────────────────────────────────────────────────────────
            s.Append("<script>");
            s.Append("function log(msg){try{window.external.ProcessMessage(JSON.stringify({type:'log',msg:(msg+'')}))}catch(e){}}");
            s.Append("function tsStr(){var d=new Date();function p(n){return(n<10?'0':'')+n}return p(d.getDate())+'/'+p(d.getMonth()+1)+'/'+d.getFullYear()+' '+p(d.getHours())+':'+p(d.getMinutes())+':'+p(d.getSeconds())}");

            // Promise polyfill
            s.Append("if(!window.Promise){window.Promise=function(fn){var cb=[],eb=[],done=false,val,err;function resolve(v){if(done)return;done=true;val=v;for(var i=0;i<cb.length;i++)cb[i](v)}");
            s.Append("function reject(e){if(done)return;done=true;err=e;for(var i=0;i<eb.length;i++)eb[i](e)}");
            s.Append("this.then=function(a,b){if(done){if(val!==undefined&&a){try{a(val)}catch(e){}}return this;}cb.push(a||function(){});eb.push(b||function(){});return this};");
            s.Append("this['catch']=function(b){if(done&&err!==undefined){try{b(err)}catch(e){}}eb.push(b||function(){});return this};try{fn(resolve,reject)}catch(e){reject(e)}}}");

            // State
            s.Append("var busy=false;var _pmap={};var _pseq=0;var _cfg={agentModel:'',reasoningEffort:'medium',tone:'default',language:'es',readonly:true,chatTimeoutSeconds:300,ui:{},tones:[]};");
            s.Append("var _ctxReady=false;var _firstMsg=null;var _pendingHistory=null;var _chatStarted=false;var _pendingAgentMsgs=[];");
            s.Append("var _agentStatusRunning=[];var _agentStatusWaiting=0;var _agentStatusTimer=null;");
            // Tiempo transcurrido en vivo del aviso de agentes (#agentStatus) — pedido explícito del
            // usuario (2026-07-22): antes el texto quedaba clavado igual sin importar si el agente
            // seguía trabajando normal o estaba colgado de verdad (reproducido en vivo: 3 agentes en
            // "esperando turno" sin cambio visible por 10+ minutos). Con el contador, una corrida
            // realmente trabada se ve trabada (el número sigue subiendo solo, sin que nada más cambie).
            s.Append("function fmtElapsed(ms){var sec=Math.max(0,Math.floor((Date.now()-ms)/1000));if(sec<60)return sec+'s';var m=Math.floor(sec/60);var r=sec%60;return m+'m '+r+'s'}");
            // Footer de agentes (Opción 3): barra compacta entre chat e input.
            // Colapsado: "●● 2 agentes activos ▸". Expandido: lista detallada.
            // Auto-expande cuando arranca un agente, auto-colapsa a los 5s de inactividad.
            // Defensa: si solo hay "waiting" sin "running" por más de 10s (bug de backend con
            // DeferredCount stale), el footer se oculta para no quedar trabado para siempre.
            s.Append("var _afTimer=null;var _afExpanded=false;var _afDotsAnim=0;var _afStaleSince=null;");
            s.Append("function toggleAgentFooter(){_afExpanded=!_afExpanded;var f=document.getElementById('agentFooter');if(_afExpanded){f.className='vis open'}else{f.className='vis'}clearTimeout(_afTimer);if(!_afExpanded)_afTimer=null;syncAgentFooterAria()}");
            s.Append("function syncAgentFooterAria(){var b=document.getElementById('agentFooterSummary');if(b)b.setAttribute('aria-expanded',_afExpanded?'true':'false')}");
            s.Append("function renderAgentFooter(){if(!_chatStarted)return;var running=_agentStatusRunning||[];var waiting=_agentStatusWaiting||0;var f=document.getElementById('agentFooter');if(!f)return;");
            // Defensa: si solo hay waiting sin running, trackear tiempo stale.
            s.Append("if(!running.length&&waiting){if(!_afStaleSince)_afStaleSince=Date.now();if(Date.now()-_afStaleSince>10000){f.className='';f.style.display='none';_afExpanded=false;clearTimeout(_afTimer);_afTimer=null;var h=document.getElementById('hist');if(h){h.style.top=document.getElementById('toolbar').offsetHeight+document.getElementById('stats').offsetHeight+'px';h.style.bottom='52px'}return}}else{_afStaleSince=null}");
            // Si no hay nada, ocultar y recuperar espacio del chat.
            s.Append("if(!running.length&&!waiting){f.className='';f.style.display='none';_afExpanded=false;clearTimeout(_afTimer);_afTimer=null;var h2=document.getElementById('hist');if(h2){h2.style.top=(document.getElementById('toolbar').offsetHeight+document.getElementById('stats').offsetHeight)+'px';h2.style.bottom='52px'}return}");
            s.Append("f.style.display='block';if(!_afExpanded)f.className='vis';");
            // Dots animados (solo por running real, no por waiting)
            s.Append("var dotsEl=document.getElementById('agentFooterDots');var dotsHtml='';for(var i=0;i<running.length;i++){dotsHtml+='<span class=\"ad\" style=\"opacity:'+(_afDotsAnim===i%3?'1':'0.3')+'\"></span>'}dotsEl.innerHTML=dotsHtml;");
            // Texto resumen
            s.Append("var txtEl=document.getElementById('agentFooterText');var parts=[];if(running.length)parts.push(running.length+' agente'+(running.length>1?'s':''));if(waiting)parts.push(waiting+' en espera');txtEl.textContent=parts.join(' · ');");
            // Primer agente + tiempo en el summary
            s.Append("if(running.length){txtEl.textContent+=' — '+running[0].label+' ('+fmtElapsed(running[0].startedAt)+')'}");
            // Detalle expandido
            s.Append("var detEl=document.getElementById('agentFooterDetail');var detHtml='';");
            s.Append("for(var j=0;j<running.length;j++){var r=running[j];detHtml+='<div class=\"agentRow\"><span class=\"arIcon\">'+String.fromCharCode(9679)+'</span><span class=\"arName\">'+r.label+'</span><span class=\"arObj\">'+r.object+'</span><span class=\"arTime\">'+fmtElapsed(r.startedAt)+'</span></div>'}");
            s.Append("for(var k=0;k<waiting;k++){detHtml+='<div class=\"agentRow wait\"><span class=\"arIcon\">'+String.fromCharCode(9675)+'</span><span class=\"arName\" style=\"flex:1\">En espera...</span></div>'}");
            s.Append("detEl.innerHTML=detHtml;syncAgentFooterAria();");
            // Ajustar altura del chat
            s.Append("adjustHistTop();}");
            // Dots animation
            s.Append("setInterval(function(){if(!_chatStarted)return;_afDotsAnim=(_afDotsAnim+1)%3;var f2=document.getElementById('agentFooter');if(f2&&f2.style.display!=='none'){var ds=f2.querySelectorAll('#agentFooterDots .ad');for(var i=0;i<ds.length;i++)ds[i].style.opacity=i%3===_afDotsAnim?'1':'0.3'}},400);");
            // Auto-expand when new agent starts
            s.Append("var _afLastTotal=0;var _origRenderAgentFooter=renderAgentFooter;renderAgentFooter=function(){var running=_agentStatusRunning||[];var total=running.length+(_agentStatusWaiting||0);if(total>_afLastTotal&&!_afExpanded){_afExpanded=true;var f3=document.getElementById('agentFooter');if(f3)f3.className='vis open';_afStaleSince=null}_afLastTotal=total;_origRenderAgentFooter();if(total&&!_afExpanded&&!_afTimer)_afTimer=setTimeout(function(){_afExpanded=false;var f4=document.getElementById('agentFooter');if(f4)f4.className='vis';_afTimer=null},5000)};");
            // Remove old renderAgentStatus reference
            s.Append("function renderAgentStatus(){renderAgentFooter()}");
            s.Append("var INLINE_MODELS=").Append(string.IsNullOrEmpty(modelsJson) ? "[]" : modelsJson).Append(";");

            // #hist tiene position:absolute con un top fijo (62px, ver CSS #hist) pensado solo para
            // toolbar+stats. #noticesArea y #agentStatus se insertan arriba de #hist en el flujo normal
            // y pueden aparecer/desaparecer en cualquier momento (SendToJs), así que su altura real no
            // está contemplada en ese top fijo — la primera tarjeta del historial quedaba tapada por el
            // aviso (bug real, reportado). Se recalcula con offsetHeight real cada vez que cambia la
            // visibilidad de cualquiera de los dos avisos, en vez de asumir una altura fija.
            s.Append("function adjustHistTop(){var h=document.getElementById('hist');if(!h)return;var tb=document.getElementById('toolbar'),st=document.getElementById('stats'),na=document.getElementById('noticesArea'),af=document.getElementById('agentFooter');var top=(tb?tb.offsetHeight:0)+(st?st.offsetHeight:0);if(na&&na.style.display!=='none')top+=na.offsetHeight;if(af&&af.style.display!=='none')top+=af.offsetHeight;h.style.top=top+'px';if(af&&af.style.display!=='none'){h.style.bottom=(52+af.offsetHeight)+'px'}else{h.style.bottom='52px'}}");

            // C# → JS: called by panel.SendToJs(json)
            s.Append("function gxOnHostMessage(json){");
            s.Append("log('gxOnMsg:'+(typeof json==='string'?'str['+json.substring(0,50)+']':'obj'));");
            s.Append("if(typeof json==='string'){try{json=JSON.parse(json)}catch(e){return}}");
            s.Append("if(!json||!json.type)return;");
            s.Append("log('gxOnMsg-type:'+json.type);");
            s.Append("switch(json.type){");
            s.Append("case'response':var p=_pmap[json.id];if(p){delete _pmap[json.id];try{p[0](JSON.parse(json.json))}catch(e){p[1](e)}}break;");
            s.Append("case'initModels':populateModels(json.models,json.error,json.hidden);break;");
            // Aviso de cambio automático de modelo (el elegido dejó de responder): mensaje en el chat; si el chat aún no arrancó, se antepone al primer mensaje.
            s.Append("case'modelNotice':if(json.text){if(_chatStarted){addMsg('a',json.text,null)}else{_firstMsg=(_firstMsg?_firstMsg+'\\n\\n':'')+json.text}}break;");
            s.Append("case'initSettings':gxInitSettings(json.settings);break;");
            s.Append("case'initHistory':gxRestoreHistory(json.history);break;");
            s.Append("case'contextProgress':gxContextProgress(json.detail,!!json.done);break;");
            // Bug real, reproducido 2026-07-19: al cerrar la cadena de fases por el camino "no quedan más
            // fases" (PostFirst → firstMessage), la burbuja de "pensando" nunca se ocultaba (a diferencia
            // de 'phaseMessage', que sí hace tb.className='thinking') — quedaba visible para siempre con
            // el último texto de sentinelProgress ("Corrigiendo (ciclo N/5)...") aunque la tarea ya había
            // terminado del todo.
            s.Append("case'firstMessage':busy=false;setBusy(false);var tbf=document.getElementById('thinkBubble');if(tbf)tbf.className='thinking';if(_chatStarted){addMsg('a',json.text,null)}else{_firstMsg=json.text}break;");
            s.Append("case'setModel':if(json.model){var mdl=document.getElementById('mdl');mdl.value=json.model;if(mdl.value!==json.model){var p=json.model.split('/');var o=document.createElement('option');o.value=json.model;o.textContent=p[p.length-1];mdl.appendChild(o);mdl.value=json.model}}break;");
            s.Append("case'confirmResult':handleConfirmResult(json.ok,json.text);break;");
            s.Append("case'thinking':var tt=document.getElementById('thinkText');if(tt)tt.textContent=json.text;var pt0=document.getElementById('progTrack');if(pt0)pt0.className='prog-track';break;");
            s.Append("case'updateStats':updateStats(json.tin||0,json.tout||0,json.cost||0);break;");
            s.Append("case'keyStatus':var el=document.getElementById(json.row+'KeyStatus');var Lk=_cfg.labels||{};if(el)el.innerHTML=json.ok?'<span style=\"color:#a6e3a1\">&#10003; '+(Lk.configuredFor||'Configurada para ')+json.provider+'</span>':'<span style=\"color:#f38ba8\">&#9888; '+(Lk.noKeyFor||'Sin key para ')+json.provider+'</span>';break;");
            s.Append("case'actionSummary':addMsg('a',json.text,null);break;");
            s.Append("case'phaseThinking':{busy=true;setBusy(true);var tb=document.getElementById('thinkBubble');if(tb){document.getElementById('hist').appendChild(tb);tb.className='thinking vis';}var tt=document.getElementById('thinkText');if(tt)tt.textContent=((_cfg.labels&&_cfg.labels.phase)||'Fase')+' '+json.number+'/'+json.total+': '+(json.text||'');var pt=document.getElementById('progTrack'),pf=document.getElementById('progFill');if(pt&&pf&&json.total>0){pt.className='prog-track vis';var pct=Math.max(2,Math.min(100,Math.round(100*json.number/json.total)));pf.style.width=pct+'%'}setTimeout(function(){var h=document.getElementById('hist');h.scrollTop=h.scrollHeight},50);break}");
            // Progreso en vivo de los ciclos de Sentinel (corrección contra GeneXus) — no toca progTrack,
            // solo el texto del bubble ya visible (de sendPrompt normal o de una fase en curso).
            s.Append("case'sentinelProgress':{var tt2=document.getElementById('thinkText');if(tt2&&json.text)tt2.textContent=json.text;break}");
            s.Append("case'phaseMessage':{if(!_chatStarted){_pendingAgentMsgs.push(json.json);break}renderPhaseMessage(json.json);break}");
            s.Append("case'serveAuth':alert('gxbrain / '+((json.auth||{}).password||'?'));break;");
            s.Append("case'resetChat':gxResetChat();break;");
            s.Append("case'loginState':gxOnLogin(json);break;");
            // Indicador persistente de agentes autónomos trabajando (ver PushAgentStatus en
            // GxBrainCoordinator.Agents.cs) — visible en welcome y en chat (misma área, fuera de los
            // dos contenedores). Se re-renderiza entero con la lista actual cada vez que llega:
            // simple y suficiente, la lista de corridas simultáneas es siempre chica.
            s.Append("case'agentStatus':{_agentStatusRunning=json.running||[];_agentStatusWaiting=json.waiting||0;renderAgentFooter();if((_agentStatusRunning.length||_agentStatusWaiting)&&!_agentStatusTimer){_agentStatusTimer=setInterval(renderAgentFooter,2000)}else if(!_agentStatusRunning.length&&!_agentStatusWaiting&&_agentStatusTimer){clearInterval(_agentStatusTimer);_agentStatusTimer=null}break}");
            s.Append("case'agentProgress':{break}");
            // href/target='_blank' no sirve aquí: el panel corre en el control WebBrowser (IE embebido),
            // que no tiene ventana propia para abrir un popup externo — el link se veía pero el click
            // no hacía nada (bug real, reportado). Un href='javascript:void(0)' tampoco: la zona de
            // seguridad del control bloquea la navegación javascript: antes de que el onclick llegue a
            // correr, así que ni siquiera se veía el intento en el log. Sin 'href' (el <a> queda con
            // cursor:pointer por CSS, sin semántica de navegación) el click SÍ dispara el onclick, que
            // manda la URL al host C# por el mismo bridge jsPost del resto del panel — C# la abre con
            // el navegador real del sistema (Process.Start).
            s.Append("case'notice':var na=document.getElementById('noticesArea');if(na){var an=document.createElement('button');an.type='button';an.className='lnk';an.textContent=json.text;an.onclick=function(){jsPost('openExternalUrl',{url:json.url});return false};na.appendChild(an);na.style.display='block'}adjustHistTop();break;");
            s.Append("}}");

            // JS → C# bridge
            s.Append("function jsPost(type,params){try{window.external.ProcessMessage(JSON.stringify({type:type,params:params||{}}))}catch(e){}}");
            s.Append("function jsCall(type,params){return new Promise(function(ok,err){var id='s'+(++_pseq);_pmap[id]=[ok,err];try{window.external.ProcessMessage(JSON.stringify({type:type,id:id,params:params||{}}))}catch(e){err(e)}})}");

            // Login con GitHub. _loginSt: checking | loggedOut | waiting | loggedIn (estado que manda el host).
            s.Append("var _loginSt='checking';var _loginUri='';var _loginCopyTimer=null;");
            s.Append("function loginShow(id,on){var e=document.getElementById(id);if(e)e.style.display=on?'block':'none'}");
            s.Append("function gxOnLogin(j){_loginSt=j.state;var ov=document.getElementById('loginOverlay');var acct=document.getElementById('acct');");
            s.Append("var msg=document.getElementById('loginMsg');if(msg)msg.textContent=j.failure||'';");
            s.Append("if(j.state==='loggedIn'){if(ov)ov.style.display='none';if(acct){acct.style.display='block';");
            s.Append("var nm=document.getElementById('acctName');if(nm){nm.textContent=(j.name&&j.name!==j.login)?(j.name+' (@'+j.login+')'):('@'+j.login);nm.title=j.validatedOnline?'Sesi\\u00F3n validada con GitHub':'Sesi\\u00F3n guardada (sin conexi\\u00F3n a GitHub)'}");
            s.Append("var av=document.getElementById('acctAvatar');if(av){if(j.avatarUrl){av.style.display='';av.src=j.avatarUrl+(j.avatarUrl.indexOf('?')>=0?'&':'?')+'s=32'}else{av.style.display='none'}}}return}");
            s.Append("if(acct)acct.style.display='none';if(ov)ov.style.display='block';");
            s.Append("loginShow('loginChecking',false);loginShow('loginStart',j.state==='loggedOut');loginShow('loginWait',j.state==='waiting');");
            s.Append("var b=document.getElementById('loginBtn');if(b){b.disabled=false;b.textContent='Inicia sesi\\u00F3n con GitHub'}");
            s.Append("if(j.state==='waiting'){_loginUri=j.verificationUri||'';var c=document.getElementById('loginCode');if(c)c.textContent=j.userCode||''}}");
            s.Append("function doLoginStart(){var b=document.getElementById('loginBtn');if(b){b.disabled=true;b.textContent='Solicitando c\\u00F3digo\\u2026'}var m=document.getElementById('loginMsg');if(m)m.textContent='';jsPost('loginStart',{})}");
            s.Append("function doLoginCopy(){jsPost('loginCopyCode',{});var b=document.getElementById('loginCopyBtn');if(b){b.textContent='C\\u00F3digo copiado';if(_loginCopyTimer)clearTimeout(_loginCopyTimer);_loginCopyTimer=setTimeout(function(){b.textContent='Copiar c\\u00F3digo'},1500)}}");
            s.Append("function doLoginOpen(){if(_loginUri)jsPost('openExternalUrl',{url:_loginUri})}");
            s.Append("function doLogout(){jsPost('loginLogout',{})}");

            // Bloques de GxBrain (pre-paso de renderMd)
            s.Append(GxBrainBlockHtml.Script);

            // Markdown renderer
            s.Append("function renderMd(raw){var s=raw,blocks=[];");
            // Protege el bloque de la tarjeta de agente colapsable (PostAgentMessageCollapsed en
            // GxBrainCoordinator.Agents.cs) ANTES de que el resto de este parser lo toque — mismo
            // mecanismo que ya usa el bloque de código de abajo (placeholder __Bn__, restaurado
            // intacto al final). Sin esto, dos bugs reales, reproducidos en vivo (2026-07-22): (1) el
            // separador de párrafos de más abajo (split por línea en blanco) partía el <div> único en
            // dos bloques independientes si el detalle traía una línea en blanco — se veían "2
            // tarjetas"; (2) sanitizeJs borra cualquier atributo onclick por seguridad (para que un
            // LLM no pueda inyectar JS), así que el toggle nunca llegaba a ejecutarse.
            s.Append("s=s.replace(/<div class='agent-collapse'>[\\s\\S]*?<\\/div>\\s*<\\/div>/g,function(m){var ph='__B'+blocks.length+'__';blocks.push(m);return ph});");
            // Bloques de GxBrain: antes del resto del parser, que no debe ver sus rieles.
            s.Append("var gx=[];s=gxbPre(s,gx);");
            s.Append("s=s.replace(/```(\\w*)\\n?([\\s\\S]*?)```/g,function(_,c1,c2){var code=c2.trim();var wasJson=false;try{code=JSON.stringify(JSON.parse(code),null,2);wasJson=true}catch(e){}var body=wasJson?escHtml(code):highlightGx(code);var ph='__B'+blocks.length+'__';var cpLbl=(_cfg.labels&&_cfg.labels.copy)||'Copiar';blocks.push('<div class=pre-wrap><button class=cp-btn onclick=\"cpCode(this)\">'+cpLbl+'</button><pre><code>'+body+'</code></pre></div>');return ph});");
            s.Append("s=s.replace(/`([^`\\n]+)`/g,function(_,c){return'<code>'+escHtml(c)+'</code>'});");
            s.Append("s=s.replace(/^### (.+)$/gm,function(_,c){return'<h3>'+sanitizeJs(c)+'</h3>'});s=s.replace(/^## (.+)$/gm,function(_,c){return'<h2>'+sanitizeJs(c)+'</h2>'});s=s.replace(/^# (.+)$/gm,function(_,c){return'<h1>'+sanitizeJs(c)+'</h1>'});");
            s.Append("s=s.replace(/^> (.+)$/gm,function(_,c){return'<blockquote>'+sanitizeJs(c)+'</blockquote>'});");
            s.Append("s=s.replace(/\\*\\*(.+?)\\*\\*/g,function(_,c){return'<strong>'+sanitizeJs(c)+'</strong>'});s=s.replace(/\\*([^*\\n]+)\\*/g,function(_,c){return'<em>'+sanitizeJs(c)+'</em>'});");
            s.Append("s=s.replace(/((?:\\|[^\\n]*\\|\\n)+)/g,function(m){var lines=m.trim().split('\\n');if(lines.length<3||!/^\\|[-:| ]+\\|$/.test(lines[1]))return m;var h='<table>';var hd=lines[0].split('|').filter(function(c){return c.trim()});h+='<thead><tr>';for(var i=0;i<hd.length;i++)h+='<th>'+sanitizeJs(hd[i].trim())+'</th>';h+='</tr></thead><tbody>';for(var r=2;r<lines.length;r++){var cells=lines[r].split('|').filter(function(c){return c.trim()});h+='<tr>';for(var j=0;j<cells.length;j++)h+='<td>'+sanitizeJs(cells[j].trim())+'</td>';h+='</tr>'}h+='</tbody></table>';return h});");
            s.Append("s=s.replace(/((?:[┌┐└┘├┤┬┴┼─│ \\n]+\\n)+)/g,function(m){var lines=m.split('\\n').filter(function(l){return/│/.test(l)&&!/[├┤┌┐└┘┬┴┼]/.test(l)});if(lines.length<2)return m;var h='<table>';for(var i=0;i<lines.length;i++){var cells=lines[i].split('│').filter(function(c){return c.trim()});if(!cells.length)continue;h+='<tr>';for(var j=0;j<cells.length;j++)h+=i?'<td>'+sanitizeJs(cells[j].trim())+'</td>':'<th>'+sanitizeJs(cells[j].trim())+'</th>';h+='</tr>'}h+='</table>';return h});");
            s.Append("s=s.split(/\\n{2,}/).map(function(para){para=para.trim();if(!para)return'';if(/^__GXB\\d+__$/.test(para))return para;if(/^<(h[1-6]|pre|ul|ol|table|blockquote|details)/.test(para))return para;return'<p>'+sanitizeJs(para.replace(/\\n/g,'<br>'))+'</p>'}).join('');");
            // Reemplazo con función: un "$" en el contenido no se interpreta como patrón.
            s.Append("gx.forEach(function(b,i){s=s.replace('__GXB'+i+'__',function(){return b})});blocks.forEach(function(b,i){s=s.replace('__B'+i+'__',function(){return b})});return s}");
            s.Append("function escHtml(s){return String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;')}");
            // Resaltado de sintaxis simple para código GeneXus: strings, comentarios, variables &x y
            // keywords en colores, sobre texto plano el código no se entiende nada a simple vista.
            s.Append("function highlightGx(raw){var toks=[];var s=String(raw);");
            s.Append("function tok(m,color,style){var i=toks.length;toks.push('<span style=\"color:'+color+(style?';'+style:'')+'\">'+escHtml(m)+'</span>');return '\\u0001'+i+'\\u0002'}");
            // Números PRIMERO: los marcadores de protección (+índice+) que arman los demás
            // pasos contienen dígitos crudos — si este paso corriera después, le pegaba al índice del
            // marcador en vez de a un número real del código (por eso aparecían dígitos sueltos en vez
            // de los nombres de variable).
            s.Append("s=s.replace(/\\b\\d+(\\.\\d+)?\\b/g,function(m){return tok(m,'#fab387')});");
            s.Append("s=s.replace(/'[^'\\n]*'|\"[^\"\\n]*\"/g,function(m){return tok(m,'#a6e3a1')});");
            s.Append("s=s.replace(/\\/\\/[^\\n]*|\\/\\*[\\s\\S]*?\\*\\//g,function(m){return tok(m,'#9399b2','font-style:italic')});");
            s.Append("s=s.replace(/&[A-Za-z_]\\w*/g,function(m){return tok(m,'#89b4fa')});");
            s.Append("s=s.replace(/\\b(If|Else|ElseIf|EndIf|For|Each|EndFor|Do|While|EndDo|Case|EndCase|Parm|Return|New|Load|Save|Delete|Commit|Rollback|Call|Sub|EndSub|in|out|inout|True|False|And|Or|Not|Procedure)\\b/g,function(m){return tok(m,'#cba6f7')});");
            s.Append("s=escHtml(s);s=s.replace(/\\u0001(\\d+)\\u0002/g,function(_,i){return toks[+i]});return s}");
            s.Append("function sanitizeJs(s){var str=String(s);str=str.replace(/<\\/?(script|iframe|object|embed|applet|html|head|body)[^>]*\\/?>/gi,'');str=str.replace(/\\s+on\\w+\\s*=\\s*(\"[^\"]*\"|'[^']*'|[^\\s>]*)/gi,'');str=str.replace(/(href|src|action)\\s*=\\s*[\"']\\s*javascript\\s*:/gi,'$1=\"#\"');return str}");
            s.Append("function cpCode(btn){var code=btn.parentElement.querySelector('code');if(!code)return;if(window.clipboardData&&window.clipboardData.setData){window.clipboardData.setData('Text',code.textContent)}else{var r=document.createRange();r.selectNodeContents(code);var s=window.getSelection();s.removeAllRanges();s.addRange(r);document.execCommand('copy');s.removeAllRanges()}var L=_cfg.labels||{};btn.textContent=L.copyOk||'OK';setTimeout(function(){btn.textContent=L.copy||'Copiar'},1500)}");

            // IE11 polyfill: details/summary
            s.Append("function initDetails(root){var cs=root.querySelectorAll('.agent-collapse-summary');for(var k=0;k<cs.length;k++){cs[k].tabIndex=0;cs[k].setAttribute('role','button');cs[k].setAttribute('aria-expanded','false')}var ds=root.querySelectorAll('details');for(var i=0;i<ds.length;i++){(function(d){if(d._ok)return;d._ok=true;var sum=d.querySelector('summary');var ul=d.querySelector('ul');if(!sum)return;sum.onclick=function(e){e.preventDefault();d.open=!d.open;(ul||d).style.display=d.open?'':'none'};if(!d.hasAttribute('open')){(ul||d).style.display='none';d.open=false}else d.open=true})(ds[i])}}");
            // Tarjetas de agente colapsadas (ver PostAgentMessageCollapsed en GxBrainCoordinator.Agents.cs).
            // Toggle chico y directo: alterna la clase 'open' del contenedor — el CSS (.agent-collapse.open)
            // se encarga de mostrar/ocultar el detalle y rotar la flecha.
            s.Append("function toggleAgentCollapse(el){var box=el.parentElement;var isOpen=(' '+box.className+' ').indexOf(' open ')>=0;box.className=isOpen?box.className.replace(/\\s*open\\s*/,''):box.className+' open';el.setAttribute('aria-expanded',isOpen?'false':'true')}");

            // Add message
            s.Append("function addMsg(role,txt,aj,fc,ap,ts){");
            s.Append("var ws=document.getElementById('welcomeScreen');if(ws)ws.style.display='none';");
            s.Append("var wrap=document.createElement('div');wrap.className='msg '+role;");
            s.Append("var lbl=document.createElement('div');lbl.className='lbl';");
            s.Append("lbl.textContent=role==='u'?((_cfg.labels&&_cfg.labels.you)||'T\u00FA'):(_cfg.ui&&_cfg.ui.assistant_label?_cfg.ui.assistant_label:'GxBrain');wrap.appendChild(lbl);");
            // Fecha/hora en el t\u00EDtulo de CADA burbuja \u2014 real (ts, guardada en BD) al restaurar
            // historial, actual (tsStr()) para un mensaje reci\u00E9n enviado. Antes no se mostraba
            // ninguna, ni siquiera al restaurar la sesi\u00F3n, lo que la hac\u00EDa sentir "nueva" (bug real
            // reportado 2026-07-16).
            s.Append("var lblTs=document.createElement('span');lblTs.style.cssText='font-size:11px;color:#9399b2;margin-left:6px;font-weight:normal';lblTs.textContent=ts||tsStr();lbl.appendChild(lblTs);");
            s.Append("if(fc){var bdg=document.createElement('span');bdg.style.cssText='font-size:11px;background:#c084fc;color:#1e1b4b;padding:1px 5px;border-radius:8px;margin-left:5px';bdg.textContent=(_cfg.labels&&_cfg.labels.cached)||'CACH\u00C9';lbl.appendChild(bdg)}");
            s.Append("if(ap===true){var bdg2=document.createElement('span');bdg2.style.cssText='font-size:11px;background:#a6e3a1;color:#1a1a2e;padding:1px 5px;border-radius:8px;margin-left:5px';bdg2.textContent=(_cfg.labels&&_cfg.labels.applied)||'APLICADO';lbl.appendChild(bdg2)}");
            s.Append("else if(ap===false){var bdg3=document.createElement('span');bdg3.style.cssText='font-size:11px;background:#f38ba8;color:#1a1a2e;padding:1px 5px;border-radius:8px;margin-left:5px';bdg3.textContent=(_cfg.labels&&_cfg.labels.notApplied)||'NO APLICADO';lbl.appendChild(bdg3)}");
            s.Append("var bbl=document.createElement('div');bbl.className='bbl';");
            s.Append("if(role==='u')bbl.textContent=txt;else{bbl.innerHTML=renderMd(txt);var tabs=bbl.querySelectorAll('table');for(var t=0;t<tabs.length;t++){var rows=tabs[t].querySelectorAll('tr');for(var r=1;r<rows.length;r++){var tds=rows[r].querySelectorAll('td');for(var d=0;d<tds.length;d++)tds[d].style.background=r%2?'#11111b':'#181825'}}initDetails(bbl)}");
            s.Append("var cpb=document.createElement('button');cpb.className='bbl-cp';cpb.title=(_cfg.labels&&_cfg.labels.copy)||'Copiar';cpb.setAttribute('aria-label',cpb.title);cpb.textContent='\u29c9';");
            s.Append("cpb.onclick=function(e){e.stopPropagation();var c=bbl.cloneNode(true);var btns=c.querySelectorAll('.bbl-cp');for(var i=0;i<btns.length;i++)btns[i].parentNode.removeChild(btns[i]);var t=(c.textContent||c.innerText||'').trim();if(!t)return;if(window.clipboardData&&window.clipboardData.setData){window.clipboardData.setData('Text',t)}else{var r=document.createRange();r.selectNodeContents(bbl);var s2=window.getSelection();s2.removeAllRanges();s2.addRange(r);document.execCommand('copy');s2.removeAllRanges()}};");
            s.Append("bbl.appendChild(cpb);");
            s.Append("wrap.appendChild(bbl);");
            s.Append("if(aj){");
            s.Append("var acts=JSON.parse(aj);var safe=aj.replace(/'/g,'&#39;');");
            s.Append("var pr=document.createElement('div');pr.className='pr';");
            s.Append("var L0=_cfg.labels||{};var hdr=document.createElement('div');hdr.className='pr-hdr';hdr.textContent=(L0.planPrefix||'Plan: ')+acts.length+(L0.planSuffix||' acci\u00F3n(es) \u2014 ')+(ts||tsStr());pr.appendChild(hdr);");
            s.Append("var groups={};acts.forEach(function(a){var key=(a.parameters.objectName||'')+'|'+(a.parameters.objectType||'');if(!groups[key])groups[key]={objectName:a.parameters.objectName,objectType:a.parameters.objectType,actions:[]};groups[key].actions.push(a)});");
            s.Append("Object.keys(groups).forEach(function(k){var g=groups[k];var card=document.createElement('div');card.className='pr-card';var t=document.createElement('div');t.className='pr-card-t';");
            s.Append("if(g.objectName){var on=document.createElement('span');on.style.cssText='color:#89b4fa';on.textContent=g.objectName;t.appendChild(on);}");
            s.Append("if(g.objectType){var ot=document.createElement('span');ot.style.cssText='color:#a6e3a1';ot.textContent=' ('+g.objectType+')';t.appendChild(ot);}");
            s.Append("var tsEl=document.createElement('span');tsEl.style.cssText='color:#9399b2;font-size:11px;margin-left:6px';tsEl.textContent=ts||tsStr();t.appendChild(tsEl);");
            s.Append("card.appendChild(t);g.actions.forEach(function(a){var row=document.createElement('div');row.style.cssText='font-size:12px;color:#cdd6f4;padding:2px 0';row.textContent='\u2022 '+(a.displaySummary||L0.action||'Acci\u00F3n');card.appendChild(row)});");
            s.Append("var cp=document.createElement('button');cp.className='card-cp';cp.title=L0.copy||'Copiar';cp.setAttribute('aria-label',cp.title);cp.textContent='\u29c9';cp.onclick=function(e){e.stopPropagation();var lines=[(g.objectName||'')+(g.objectType?' ('+g.objectType+')':'')];g.actions.forEach(function(a){lines.push('\u2022 '+(a.displaySummary||L0.action||'Acci\u00F3n'))});var txt=lines.join('\\n');if(window.clipboardData&&window.clipboardData.setData){window.clipboardData.setData('Text',txt)}else{var ta=document.createElement('textarea');ta.value=txt;ta.style.position='fixed';ta.style.left='-9999px';document.body.appendChild(ta);ta.select();document.execCommand('copy');document.body.removeChild(ta)}};card.appendChild(cp);");
            s.Append("");
            s.Append("pr.appendChild(card)});");
            s.Append("var btns=document.createElement('div');btns.className='pr-btns';btns.innerHTML=\"<button class=pcf onclick=\\\"cnf(this)\\\" data-aj='\"+safe+\"'>\"+(L0.confirmPlan||'\u2713 Confirmar Plan')+\"</button><button class=pcl onclick=\\\"cnc(this)\\\">\"+(L0.cancelX||'\u2717 Cancelar')+\"</button>\";pr.appendChild(btns);wrap.appendChild(pr)}");
            s.Append("document.getElementById('hist').appendChild(wrap);setTimeout(function(){var h=document.getElementById('hist');h.scrollTop=h.scrollHeight},50)}");

            // Red de seguridad: el modelo a veces mete jerga interna (SourcePart, RulesPart, etc.) en
            // description/scope del plan de fases a pesar de las instrucciones — esto lo limpia siempre,
            // sin depender de que el modelo se porte bien.
            s.Append("function friendlyPart(s){if(!s)return s;var L=_cfg.labels||{};return String(s)");
            s.Append(".replace(/\\bSourcePart\\b/gi,function(){return L.partSource||'el código'})");
            s.Append(".replace(/\\bRulesPart\\b/gi,function(){return L.partRules||'las reglas y parámetros'})");
            s.Append(".replace(/\\bVariablesPart\\b/gi,function(){return L.partVariables||'las variables'})");
            s.Append(".replace(/\\bEventsPart\\b/gi,function(){return L.partEvents||'los eventos'})");
            s.Append(".replace(/\\bWebFormPart\\b/gi,function(){return L.partWebForm||'el formulario web'})");
            s.Append(".replace(/\\bFormPart\\b/gi,function(){return L.partForm||'el formulario'})");
            s.Append(".replace(/\\bTablePart\\b/gi,function(){return L.partTable||'la tabla'})}");

            // Phase plan
            s.Append("function addPhasePlan(bbl,phases,autoConfirmed){var Lp=_cfg.labels||{};");
            s.Append("var pp=document.createElement('div');pp.className='phase-plan';");
            s.Append("var hdr=document.createElement('div');hdr.className='phase-plan-hdr';hdr.textContent=(Lp.phasePlanPrefix||'Plan de fases (')+phases.length+(Lp.phasePlanSuffix||') — ')+tsStr();pp.appendChild(hdr);");
            s.Append("phases.forEach(function(p){");
            s.Append("var row=document.createElement('div');row.className='phase-row';");
            s.Append("var html='<span class=phase-num>'+(Lp.phase||'Fase')+' '+p.number+'</span><span style=\"color:#9399b2;font-size:11px;margin-right:6px\">'+tsStr()+'</span>';");
            s.Append("if(p.objectNames&&p.objectNames.length)html+='<span class=phase-obj>'+p.objectNames.join(', ')+'</span>';");
            s.Append("html+=escHtml(friendlyPart(p.description)||'');");
            s.Append("if(p.scope)html+='<span class=phase-scope>'+escHtml(friendlyPart(p.scope))+'</span>';");
            s.Append("row.innerHTML=html;pp.appendChild(row)});");
            s.Append("var safe=JSON.stringify(phases).replace(/'/g,'&#39;');");
            s.Append("var btns=document.createElement('div');btns.className='phase-btns';");
            s.Append("if(autoConfirmed){btns.innerHTML='<span style=\"color:#a6e3a1;font-size:12px\">'+(Lp.phasesStarted||'✓ Fases iniciadas. Ejecutando fase 1…')+'</span>'}");
            s.Append("else{btns.innerHTML=\"<button class=pcf onclick=\\\"cnfPhase(this)\\\" data-phases='\"+safe+\"'>\"+(Lp.approvePhasePlan||'✓ Aprobar Plan de Fases')+\"</button><button class=pcl onclick=\\\"cnc(this)\\\">\"+(Lp.cancelX||'✗ Cancelar')+\"</button>\"}");
            s.Append("pp.appendChild(btns);bbl.appendChild(pp)}");

            // Cuerpo real de 'phaseMessage', extraído a función para poder diferirlo (ver
            // _pendingAgentMsgs): un agente autónomo puede postear un mensaje ANTES de que el
            // usuario haya tocado el welcome screen (abrir un objeto no requiere iniciar el chat) —
            // sin esto, addMsg ocultaba #welcomeScreen a mitad de sesión sin que el usuario hiciera
            // nada, "perdiendo" la pantalla de bienvenida (bug real, reportado 2026-07-21).
            s.Append("function renderPhaseMessage(rawJson){busy=false;setBusy(false);var tb2=document.getElementById('thinkBubble');if(tb2)tb2.className='thinking';var pd=JSON.parse(rawJson);addMsg('a',pd.explanation,pd.actionsJson,pd.fromCache,pd.applied);if(pd.phasePlanJson){log('phasePlan[phaseMessage]:recibido len='+pd.phasePlanJson.length);try{var phParsed=JSON.parse(pd.phasePlanJson);log('phasePlan[phaseMessage]:parseado count='+(phParsed&&phParsed.length));var lastBbl=document.querySelector('#hist .a:last-child .bbl');log('phasePlan[phaseMessage]:lastBbl='+(lastBbl?'OK':'NULL'));if(lastBbl){addPhasePlan(lastBbl,phParsed,!!pd.phasePlanAutoConfirmed);log('phasePlan[phaseMessage]:addPhasePlan OK')}}catch(phE){log('phasePlan[phaseMessage]:ERROR '+(phE&&phE.message))}}else{log('phasePlan[phaseMessage]:sin phasePlanJson')}setDot(pd.fromCache?'cached':'ok');updateStats(pd.tokensIn||0,pd.tokensOut||0,pd.costUsd||0)}");

            // Tarjeta de selección de secciones del reporte /docs — tildadas por defecto salvo que
            // el ítem traiga checked:false explícito (ej. 'Seguridad y despliegue (GAM)' del
            // técnico, opt-in) — el usuario destilda/tilda lo que quiera. 'payload' =
            // {view, funcional:[titulos], tecnico:[titulos]}.
            s.Append("function addDocsSectionPicker(bbl,payload){var Ld=_cfg.labels||{};");
            s.Append("var box=document.createElement('div');box.className='phase-plan';");
            s.Append("var hdr=document.createElement('div');hdr.className='phase-plan-hdr';hdr.textContent=Ld.reportSections||'Secciones del reporte';box.appendChild(hdr);");
            s.Append("function grp(vista,titles){if(!titles||!titles.length)return;");
            s.Append("var g=document.createElement('div');g.style.margin='4px 0';");
            s.Append("var gt=document.createElement('div');gt.style.cssText='font-size:11px;color:#9399b2;margin:4px 0 2px;text-transform:uppercase';gt.textContent=vista==='funcional'?(Ld.functional||'Funcional'):(Ld.technical||'Técnico');g.appendChild(gt);");
            s.Append("for(var i=0;i<titles.length;i++){");
            s.Append("var row=document.createElement('label');row.style.cssText='display:block;padding:3px 0;cursor:pointer';");
            s.Append("var it=titles[i];");
            s.Append("var chk=it.checked===false?'':' checked';");
            s.Append("row.innerHTML='<div style=\"font-size:12px\"><input type=checkbox'+chk+' data-vista=\"'+vista+'\" data-idx=\"'+i+'\" style=\"margin-right:6px\">'+escHtml(it.title)+'</div>'+" +
                     "'<div style=\"font-size:11px;color:#9399b2;margin-left:20px;line-height:1.35\">'+escHtml(it.description||'')+'</div>';");
            s.Append("g.appendChild(row)}");
            s.Append("box.appendChild(g)}");
            s.Append("grp('funcional',payload.funcional);grp('tecnico',payload.tecnico);");
            // Estilo (sketch) y sombra de los diagramas D2 DEJARON de preguntarse aquí: ahora cada
            // diagrama del visor HTML trae su propio selector de tema/estilo y un toggle de sombra
            // en el toolbar (pedido explícito 2026-07-16, como el selector de play.d2lang.com) —
            // ya no hace falta elegir una opción global fija antes de generar el reporte.
            // Animación de flujo (líneas animadas en sentido de la flecha) en Flujos de trabajo /
            // Arquitectura y dependencias — default SÍ; si se destilda, esos diagramas quedan con
            // líneas fijas (pedido explícito 2026-07-16).
            s.Append("var animRow=document.createElement('div');animRow.style.cssText='margin:8px 0;padding-top:6px;border-top:1px solid #313244';");
            s.Append("animRow.innerHTML='<label style=\"font-size:12px;cursor:pointer\"><input type=checkbox id=dpsAnimate checked style=\"margin-right:6px\">'+(Ld.animateFlow||'Animar el flujo en los diagramas de secuencia/dependencias')+'</label>';");
            s.Append("box.appendChild(animRow);");
            s.Append("var btns=document.createElement('div');btns.className='phase-btns';");
            s.Append("var btnGen=document.createElement('button');btnGen.className='pcf';btnGen.textContent=Ld.generateReport||'📄 Generar reporte';");
            s.Append("var btnCancel=document.createElement('button');btnCancel.className='pcl';btnCancel.textContent=Ld.cancelX||'✗ Cancelar';");
            s.Append("btnGen.onclick=function(){");
            s.Append("var checks=box.querySelectorAll('input[type=checkbox]:not(#dpsAnimate)');var sel={funcional:[],tecnico:[]};");
            s.Append("for(var i=0;i<checks.length;i++){var c=checks[i];if(c.checked){var vs=c.getAttribute('data-vista');var ix=parseInt(c.getAttribute('data-idx'),10);sel[vs].push(payload[vs][ix].title)}}");
            s.Append("var animateOn=!!document.getElementById('dpsAnimate').checked;");
            s.Append("btnGen.disabled=true;btnCancel.disabled=true;btnGen.textContent='...';");
            s.Append("jsCall('confirmDocsSections',{view:payload.view,funcional:sel.funcional,tecnico:sel.tecnico,animate:animateOn}).then(function(r){");
            s.Append("box.innerHTML='<span style=\"color:#a6e3a1\">'+escHtml(r.explanation||Ld.reportStarted||'✓ Generación iniciada')+'</span>'");
            s.Append("})['catch'](function(e){box.innerHTML='<span style=\"color:#f38ba8\">'+(Ld.errorPrefix||'Error: ')+e.message+'</span>'})};");
            s.Append("btnCancel.onclick=function(){box.innerHTML='<span style=\"color:#9399b2\">'+(Ld.cancelledX||'✗ Cancelado')+'</span>'};");
            s.Append("btns.appendChild(btnGen);btns.appendChild(btnCancel);box.appendChild(btns);bbl.appendChild(box)}");

            // Confirm/cancel plan
            s.Append("function cnf(btn){var Lc=_cfg.labels||{};var aj=btn.getAttribute('data-aj');btn.disabled=true;btn.nextSibling.disabled=true;btn.textContent='...';jsCall('confirmPlan',{aj:aj}).then(function(r){if(r.ok&&r.readOnly){roAfter(btn,aj,r);return}if(r.ok){var gxo=[];if(r.explanation)gxbPre(r.explanation,gxo);btn.parentElement.innerHTML=(gxo.length?renderMd(r.explanation):r.explanation)||('<span style=\"color:#a6e3a1\">'+(Lc.planConfirmed||'\u2713 Plan confirmado')+'</span>')}else{btn.parentElement.innerHTML='<span style=\"color:#f38ba8\">'+(Lc.errorPrefix||'Error: ')+(r.error||'')+'</span>'}})['catch'](function(e){btn.parentElement.innerHTML='<span style=\"color:#f38ba8\">'+(Lc.errorPrefix||'Error: ')+e.message+'</span>'})}");
            s.Append("function roAfter(btn,aj,r){var b=btn.parentNode;var pr=b.parentNode;var cl=_cfg.labels||{};var note=document.createElement('div');note.style.cssText='font-size:12px;color:#cdd6f4;padding:4px 0';var gxo=[];if(r.explanation)gxbPre(r.explanation,gxo);note.innerHTML=(gxo.length?renderMd(r.explanation):(r.explanation||''));if(pr._ro&&pr._ro.parentNode)pr._ro.parentNode.removeChild(pr._ro);if(r.readOnly==='complete'){pr.parentNode.replaceChild(note,pr);return}pr._ro=note;pr.parentNode.insertBefore(note,pr.nextSibling);b.innerHTML='<button class=pcf>'+(r.reviewLabel||'Ya lo hice, revisar')+'</button><button class=pcl onclick=cnc(this)>'+(cl.cancelX||'\u2717 Cancelar')+'</button>';var nb=b.firstChild;nb.onclick=function(){nb.disabled=true;b.lastChild.disabled=true;nb.textContent='...';jsCall('confirmPlan',{aj:aj}).then(function(r2){if(r2.ok){roAfter(nb,aj,r2)}else{b.innerHTML='<span style=color:#f38ba8>'+(r2.error||'')+'</span>'}})['catch'](function(e){b.innerHTML='<span style=color:#f38ba8>'+e.message+'</span>'})}}");
            s.Append("function cnc(btn){var Lc=_cfg.labels||{};btn.disabled=true;if(btn.nextSibling)btn.nextSibling.disabled=true;var par=btn.parentElement;jsCall('cancelPlan',{}).then(function(){par.innerHTML='<span style=\"color:#9399b2\">'+(Lc.planCancelled||'\u2717 Plan cancelado')+'</span>'})['catch'](function(){par.innerHTML='<span style=\"color:#9399b2\">'+(Lc.planCancelled||'\u2717 Plan cancelado')+'</span>'})}");
            s.Append("function cnfPhase(btn){var Lc=_cfg.labels||{};var ph=btn.getAttribute('data-phases');btn.disabled=true;btn.nextSibling.disabled=true;btn.textContent='...';jsCall('confirmPhasePlan',{phases:ph}).then(function(r){if(r.ok){btn.parentElement.innerHTML='<span style=\"color:#a6e3a1\">'+(Lc.phasesStarted||'\u2713 Fases iniciadas. Ejecutando fase 1\u2026')+'</span>'}else{btn.parentElement.innerHTML='<span style=\"color:#f38ba8\">'+(Lc.errorPrefix||'Error: ')+(r.error||'')+'</span>'}})['catch'](function(e){btn.parentElement.innerHTML='<span style=\"color:#f38ba8\">'+(Lc.errorPrefix||'Error: ')+e.message+'</span>'})}");

            // Send prompt
            s.Append("function hk(e){if(e.keyCode===13&&!e.shiftKey){e.preventDefault();snd();return}if(e.ctrlKey&&e.keyCode===65){var t=e.target||e.srcElement;if(t.id!=='txt')return;e.preventDefault();t.select()}return true}");
            s.Append("function snd(){if(busy)return;if(_loginSt!=='loggedIn')return;if(!_ctxReady){addStatusMsg((_cfg.labels&&_cfg.labels.generatingContextWait)||'Generando el contexto de la KB\u2026 esper\u00E1 unos segundos.');return;}");
            s.Append("var t=document.getElementById('txt');var v=t.value.trim();if(!v)return;t.value='';busy=true;setBusy(true);addMsg('u',v,null);");
            s.Append("var tb=document.getElementById('thinkBubble');if(tb){document.getElementById('hist').appendChild(tb);tb.className='thinking vis';}");
            s.Append("jsCall('sendPrompt',{text:v}).then(function(d){if(tb)tb.className='thinking';");
            s.Append("addMsg('a',d.explanation,d.actionsJson,d.fromCache,d.applied);if(d.phasePlanJson){log('phasePlan[sendPrompt]:recibido len='+d.phasePlanJson.length);try{var phParsed=JSON.parse(d.phasePlanJson);log('phasePlan[sendPrompt]:parseado count='+(phParsed&&phParsed.length));var lastBbl=document.querySelector('#hist .a:last-child .bbl');log('phasePlan[sendPrompt]:lastBbl='+(lastBbl?'OK':'NULL'));if(lastBbl){addPhasePlan(lastBbl,phParsed,!!d.phasePlanAutoConfirmed);log('phasePlan[sendPrompt]:addPhasePlan OK')}}catch(phE){log('phasePlan[sendPrompt]:ERROR '+(phE&&phE.message))}}else{log('phasePlan[sendPrompt]:sin phasePlanJson en d');}");
            s.Append("if(d.docsPickerJson){try{var dpParsed=JSON.parse(d.docsPickerJson);var lastBbl2=document.querySelector('#hist .a:last-child .bbl');if(lastBbl2)addDocsSectionPicker(lastBbl2,dpParsed)}catch(dpE){log('docsPicker:ERROR '+(dpE&&dpE.message))}}");
            s.Append("setDot(d.fromCache?'cached':'ok');");
            s.Append("applyToneUI();updateStats(d.tokensIn||0,d.tokensOut||0,d.costUsd||0);busy=false;setBusy(false)})['catch'](function(e){if(tb)tb.className='thinking';addMsg('a',((_cfg.labels&&_cfg.labels.errorPrefix)||'Error: ')+e.message,null);setDot('err');busy=false;setBusy(false)});");
            s.Append("}");
            // Botón "Detener": mientras hay un prompt en curso, el botón de enviar se convierte en esto.
            // Pide la cancelación al backend — la propia promise de sendPrompt (arriba) resuelve sola
            // cuando ProcessPrompt vuelve con "⏹ Operación cancelada.", y ahí setBusy(false) restaura el
            // botón normal. Antes de esperar esa respuesta (que puede tardar hasta el próximo punto de
            // chequeo dentro del ciclo de DryRun/Sentinel — nunca más de una acción o un ciclo suelto,
            // pero no es instantáneo a nivel de reloj) el botón se BLOQUEA de una (un solo clic, no admite
            // más) y cambia a 'Deteniendo…', y el bubble de 'pensando' avisa que está esperando el punto
            // seguro para cortar — sin esto, un clic en Detener no mostraba NINGÚN cambio visible hasta
            // que el turno terminaba de desenrollarse, y parecía que el botón no hacía nada (bug real
            // reportado por el usuario).
            s.Append("function stopCurrent(){var btn=document.getElementById('send');if(btn.disabled)return;btn.disabled=true;btn.onclick=null;btn.textContent=(_cfg.labels&&_cfg.labels.stopping)||'⏹ Deteniendo…';");
            s.Append("var tt=document.getElementById('thinkText');if(tt)tt.textContent=(_cfg.labels&&_cfg.labels.stoppingWait)||'Deteniendo… esperando el punto seguro para cortar todo.';");
            s.Append("var tb=document.getElementById('thinkBubble');if(tb)tb.className='thinking vis';");
            s.Append("jsCall('stopPrompt',{})}");
            s.Append("function addStatusMsg(txt){var ws=document.getElementById('welcomeScreen');if(ws)ws.style.display='none';var wrap=document.createElement('div');wrap.style.cssText='padding:3px 12px;font-size:11px;color:#9399b2;font-style:italic';wrap.textContent=txt;document.getElementById('hist').appendChild(wrap)}");

            // Helpers
            s.Append("function setDot(s){document.getElementById('dot').style.background=s==='ok'?'#a6e3a1':s==='cached'?'#c084fc':'#f38ba8'}");
            s.Append("function setBusy(b){var s=document.getElementById('send');if(b){s.textContent='...';s.disabled=true;}else{s.disabled=false;s.onclick=snd;applyToneUI();}}");
            s.Append("function updateStats(tin,tout,cost){document.getElementById('stIn').textContent=tin.toLocaleString();document.getElementById('stOut').textContent=tout.toLocaleString();document.getElementById('stCost').textContent=Number(cost).toFixed(4)}");

            // Idioma efectivo: solo 'en'/'pt' cambian algo, cualquier otro valor (incluido legado
            // 'auto') se trata como 'es' — mismo criterio que el lado C# (Msg.Pick).
            s.Append("function langKey(v){return v==='en'?'en':(v==='pt'?'pt':'es')}");
            // Recalcula _cfg.ui (UI del tono activo) y _cfg.labels (chrome fijo) para el idioma
            // EFECTIVO actual, a partir de los paquetes con los 3 idiomas que ya llegaron en gxInitSettings
            // — sin esto, cambiar el idioma en Ajustes no tenía de dónde sacar los textos nuevos y
            // placeholder/botón Enviar/modal seguían mostrando el idioma con el que se abrió el panel.
            s.Append("function resolveLangConfig(){var lk=langKey(_cfg.language);_cfg.labels=(_cfg.labelsAll&&_cfg.labelsAll[lk])||{};");
            s.Append("var t=(_cfg.tones||[]).filter(function(x){return x.id===_cfg.tone})[0];_cfg.ui=(t&&t.ui&&t.ui[lk])||{};");
            s.Append("var tp=document.getElementById('tonePreview');if(tp)tp.textContent=(_cfg.ui&&_cfg.ui.tone_preview)||''}");

            // Settings
            s.Append("function gxInitSettings(json){try{log('gxInitSettings-start');var s=JSON.parse(json);for(var k in s)if(s.hasOwnProperty(k))_cfg[k]=s[k];log('gxInitSettings-tones:'+(_cfg.tones?('len='+_cfg.tones.length):'null'));");
            s.Append("_cfg.tones.forEach(function(t){var o=document.createElement('option');o.value=t.id;o.textContent=t.name;document.getElementById('mdlTone').appendChild(o)});");
            s.Append("document.getElementById('mdlTone').value=_cfg.tone||'default';");
            s.Append("document.getElementById('mdlLang').value=langKey(_cfg.settingLanguage);");
            s.Append("document.getElementById('chkReadonly').checked=!!_cfg.readonly;");
            s.Append("document.getElementById('cfgTimeout').value=_cfg.chatTimeoutSeconds||300;");
            s.Append("document.getElementById('cfgDocsExcluded').value=_cfg.docsExcludedObjects||'';");
            s.Append("document.getElementById('reasoningLvl').value=_cfg.reasoningEffort||'medium';");
            s.Append("resolveLangConfig();");
            s.Append("applyToneUI();applyPanelLabels()}catch(e){}}");

            s.Append("function applyToneUI(){var u=_cfg.ui||{};if(u.send)document.getElementById('send').textContent=u.send;if(u.placeholder)document.getElementById('txt').placeholder=u.placeholder}");

            // Aplica los textos fijos del chrome (modal de config, disclaimer, botones) según el
            // idioma — a diferencia de applyToneUI (que cambia con el TONO), esto solo cambia con
            // el IDIOMA, así que corre una vez al cargar y de nuevo cada vez que cambia el idioma.
            s.Append("function applyPanelLabels(){var L=_cfg.labels||{};function t(id,v){var e=document.getElementById(id);if(e&&v)e.textContent=v}");
            s.Append("function a(id,v,noTitle){var e=document.getElementById(id);if(e&&v){e.setAttribute('aria-label',v);if(!noTitle)e.title=v}}");
            s.Append("a('cfgBtn',L.settings);a('sessionBtn',L.newSession);a('mdl',L.chatModel);a('reasoningLvl',L.reasoningLevel);a('txt',L.messageBox,true);");
            s.Append("t('nsTitle',L.newSessionAsk);t('nsTxt',L.newSessionDesc);t('nsOkBtn',L.newSession);t('nsCancelBtn',L.cancel);");
            s.Append("t('sessionBtn',L.sessionBtn);t('mdlLoadingOpt',L.loadingModels);t('configTitle',L.configTitle);");
            s.Append("t('saveChatKeyBtn',L.save);t('agentModelLbl',L.agentModel);t('mdlAgentLoadingOpt',L.loading);t('agentDescTxt',L.agentDesc);t('saveAgentKeyBtn',L.save);");
            s.Append("t('responseToneLbl',L.responseTone);t('languageLbl',L.language);");
            s.Append("t('readOnlyLbl',L.readOnly);");
            s.Append("t('readOnlyDescTxt',L.readOnlyDesc);t('maxRespTimeLbl',L.maxResponseTime);t('excludeFuncLbl',L.excludeFromFunctional);");
            s.Append("var exIn=document.getElementById('cfgDocsExcluded');if(exIn&&L.excludePlaceholder)exIn.placeholder=L.excludePlaceholder;");
            s.Append("t('excludeDescTxt',L.excludeDesc);var mc=document.getElementById('mClose');if(mc&&L.close)mc.textContent=L.close;");
            s.Append("t('discTitleTxt',L.discTitle);t('discP1Txt',L.discP1);t('discP2Txt',L.discP2);t('discP3Txt',L.discP3);t('discAcceptBtn',L.discAccept);t('discCancelBtn',L.cancel);");
            s.Append("var cn=document.getElementById('ctxNews');if(cn&&!_ctxReady&&L.preparingContext)cn.textContent=L.preparingContext;");
            s.Append("var scb=document.getElementById('startChatBtn');if(scb&&!_ctxReady&&L.generatingContext)scb.textContent=L.generatingContext;}");
            s.Append("function onAgentMdlChange(v){_cfg.agentModel=v}");
            s.Append("function onToneChange(v){_cfg.tone=v;resolveLangConfig();applyToneUI()}");
            // Cambio de idioma: efecto INMEDIATO en el cliente (placeholder, botón Enviar, modal de
            // Ajustes, disclaimer) — antes solo guardaba la variable y recién se veía reflejado la
            // próxima vez que se abría el panel (bug real reportado: "seleccioné portugués pero el
            // input box y el botón siguen en español").
            s.Append("function onLangChange(v){_cfg.settingLanguage=v;_cfg.language=v;resolveLangConfig();applyToneUI();applyPanelLabels()}");
            s.Append("function onTimeoutChange(v){_cfg.chatTimeoutSeconds=parseInt(v)||300}");
            s.Append("function onDocsExcludedChange(v){_cfg.docsExcludedObjects=v}");

            // Settings open/close
            s.Append("function openCfg(){");
            s.Append("var ma=document.getElementById('mdlAgent');var mc=document.getElementById('mdl');");
            s.Append("if(ma&&mc&&ma.options.length<=1&&mc.options.length>1){ma.innerHTML=mc.innerHTML;ma.value=_cfg.agentModel||''}");
            s.Append("updateKeyLabels();");
            s.Append("document.getElementById('mOverlay').className='open';");
            s.Append("var g=document.getElementById('ctxGate');if(g)g.style.display='none';document.getElementById('mBox').focus()}");
            s.Append("function closeCfg(){document.getElementById('mOverlay').className='';jsPost('saveSettings',{settings:JSON.stringify(_cfg)});");
            s.Append("var g=document.getElementById('ctxGate');if(g&&!_ctxReady)g.style.display='';document.getElementById('cfgBtn').focus()}");
            // Esc cierra el diálogo de más arriba; Enter y Espacio abren los avisos plegados (27, 13 y 32).
            s.Append("document.onkeydown=function(e){e=e||window.event;var tg=e.target||e.srcElement;if((e.keyCode===13||e.keyCode===32)&&tg&&tg.className==='agent-collapse-summary'){toggleAgentCollapse(tg);return false}if(e.keyCode!==27)return true;function op(id){return document.getElementById(id).className==='open'}");
            s.Append("if(op('nsOverlay'))closeNewSess();else if(op('discOverlay')){discCancel();document.getElementById('chkReadonly').focus()}else if(op('mOverlay'))closeCfg();else return true;return false};");

            // API key management
            s.Append("function providerOf(m){if(!m)return'';return m.split('/')[0]||''}");
            s.Append("function updateKeyLabels(){");
            s.Append("var cp=providerOf(document.getElementById('mdl').value);");
            s.Append("var ap=providerOf(_cfg.agentModel);");
            s.Append("var cl=document.getElementById('chatKeyLabel');if(cl)cl.textContent=cp||'?';");
            s.Append("var al=document.getElementById('agentKeyLabel');if(al)al.textContent=ap||'?';");
            s.Append("var apiKeyOfLbl=(_cfg.labels&&_cfg.labels.apiKeyOf)||'API key de ';");
            s.Append("var chi=document.getElementById('chatApiKey');if(chi)chi.placeholder=apiKeyOfLbl+(cp||'...');");
            s.Append("var ahi=document.getElementById('agentApiKey');if(ahi){ahi.placeholder=apiKeyOfLbl+(ap||'...');ahi.setAttribute('aria-label',ahi.placeholder)}");
            s.Append("if(cp)jsPost('checkAuth',{provider:cp,row:'chat'});");
            s.Append("if(ap&&ap!==cp)jsPost('checkAuth',{provider:ap,row:'agent'});}");
            s.Append("function saveKeyForChat(){var prov=providerOf(document.getElementById('mdl').value);");
            s.Append("var key=document.getElementById('chatApiKey').value.trim();if(!key||!prov)return;");
            s.Append("jsCall('saveApiKey',{provider:prov,key:key}).then(function(r){document.getElementById('chatApiKey').value='';if(r)jsPost('checkAuth',{provider:prov,row:'chat'})})}");
            s.Append("function saveKeyForAgent(){var prov=providerOf(_cfg.agentModel);");
            s.Append("var key=document.getElementById('agentApiKey').value.trim();if(!key||!prov)return;");
            s.Append("jsCall('saveApiKey',{provider:prov,key:key}).then(function(r){document.getElementById('agentApiKey').value='';if(r)jsPost('checkAuth',{provider:prov,row:'agent'})})}");

            // Readonly toggle
            s.Append("function onReadonlyChange(checked){");
            s.Append("if(!checked){document.getElementById('discOverlay').className='open';document.getElementById('chkReadonly').checked=true}");
            s.Append("else{_cfg.readonly=true}}");
            s.Append("function discConfirm(){document.getElementById('discOverlay').className='';document.getElementById('chkReadonly').checked=false;_cfg.readonly=false}");
            s.Append("function discCancel(){document.getElementById('discOverlay').className='';document.getElementById('chkReadonly').checked=true;_cfg.readonly=true}");

            // Model management
            s.Append("function retryModels(){jsPost('getModels',{})}");
            s.Append("function populateModels(models,err,hidden){var mdl=document.getElementById('mdl');var mda=document.getElementById('mdlAgent');var _curC=mdl.value,_curA=mda?mda.value:'';var Lm=_cfg.labels||{};var rb=document.getElementById('mdlRetry');if(!models||!models.length){var why=(Lm.noModels||'Sin modelos')+(err?': '+err:'');mdl.innerHTML='<option value=\"\">'+escHtml(why)+'</option>';if(mda)mda.innerHTML=mdl.innerHTML;if(!rb){rb=document.createElement('button');rb.id='mdlRetry';rb.className='tbBtn';rb.onclick=retryModels;mdl.parentNode.appendChild(rb)}rb.textContent=Lm.retry||'Reintentar';rb.style.display='';return}if(rb)rb.style.display='none';");
            s.Append("mdl.innerHTML='<option value=\"\">'+(Lm.selectModel||'-- Seleccionar modelo --')+'</option>';");
            // Agrupación: primero "Free" (misma regla que GetFirstFreeModel: id con 'free' o proveedor 'opencode'),
            // luego un grupo por proveedor (prefijo antes de '/'), ordenados alfabéticamente. <optgroup> funciona en IE11.
            s.Append("var _free=[],_byProv={},_provs=[];models.forEach(function(m){var pv=m.id.indexOf('/')>0?m.id.split('/')[0]:'otros';if(m.id.indexOf('free')>=0||pv==='opencode'){_free.push(m);return}if(!_byProv[pv]){_byProv[pv]=[];_provs.push(pv)}_byProv[pv].push(m)});");
            s.Append("var _cmp=function(a,b){return a.id<b.id?-1:(a.id>b.id?1:0)};_free.sort(_cmp);_provs.sort();");
            s.Append("var _nr=' '+(Lm.noResponds||'(no responde)');var _addGrp=function(label,list,full,extra){if(!list.length&&!extra)return;var g=document.createElement('optgroup');g.label=label;for(var i=0;i<list.length;i++){var o=document.createElement('option');o.value=list[i].id;var sl=list[i].id.indexOf('/');o.textContent=((full||sl<0)?list[i].id:list[i].id.substring(sl+1))+(list[i].noResponde?_nr:'');g.appendChild(o)}if(extra){var ox=document.createElement('option');ox.value='';ox.disabled=true;ox.textContent=extra;g.appendChild(ox)}mdl.appendChild(g)};");
            s.Append("_addGrp(Lm.freeModels||'Free',_free,true,hidden>0?(hidden+' '+(Lm.hiddenFree||'modelos gratis ocultos (no responden)')):null);for(var pi=0;pi<_provs.length;pi++){_byProv[_provs[pi]].sort(_cmp);_addGrp(_provs[pi],_byProv[_provs[pi]],false)}");
            s.Append("mdl.disabled=false;if(_curC)mdl.value=_curC;if(mda){mda.innerHTML=mdl.innerHTML;mda.value=_curA||_cfg.agentModel||''}}");
            s.Append("function onMdlChange(m){if(m){jsPost('setModel',{model:m});updateKeyLabels()}}");
            s.Append("function onReasoningChange(v){if(v){_cfg.reasoningEffort=v;jsPost('setReasoningEffort',{level:v})}}");
            s.Append("function restoreModel(){log('restoreModel-start');jsCall('getModel',{}).then(function(m){log('restoreModel-got:'+m);if(m){var mdl=document.getElementById('mdl');mdl.value=m;if(mdl.value!==m){var p=m.split('/');var o=document.createElement('option');o.value=m;o.textContent=p[p.length-1];mdl.appendChild(o);mdl.value=m}}})['catch'](function(e){log('restoreModel-err:'+e.message)})}");

            // Session
            s.Append("function askNewSess(){if(!document.querySelector('#hist .msg')&&!busy){newSess();return}document.getElementById('nsOverlay').className='open';document.getElementById('nsCancelBtn').focus()}");
            s.Append("function closeNewSess(){document.getElementById('nsOverlay').className='';document.getElementById('sessionBtn').focus()}");
            s.Append("function confirmNewSess(){closeNewSess();newSess()}");
            s.Append("function newSess(){jsPost('newSession',{});var h=document.getElementById('hist');");
            s.Append("Array.prototype.slice.call(h.querySelectorAll('.msg')).forEach(function(m){h.removeChild(m)});");
            s.Append("var ws=document.getElementById('welcomeScreen');if(ws)ws.style.display='';");
            s.Append("var g=document.getElementById('ctxGate');if(g){g.className='';g.style.display='';}");
            s.Append("var inp=document.getElementById('inparea');if(inp)inp.style.display='none';");
            // Reset completo: sin esto, si quedaba busy=true trabado (ej. una fase colgada — el motivo
            // más probable para que alguien busque este botón), "Nueva sesión" limpiaba el historial
            // pero el botón de enviar seguía inutilizable ("...") y el texto tipeado seguía ahí.
            s.Append("busy=false;setBusy(false);var t=document.getElementById('txt');if(t)t.value='';");
            s.Append("var tb=document.getElementById('thinkBubble');if(tb)tb.className='thinking';}");

            // History
            s.Append("function gxRestoreHistory(json){_pendingHistory=json}");

            // Cambio de KB/environment con panel ya abierto: borra las tarjetas de la KB anterior
            // y vuelve al gate de bienvenida para que el 'initHistory' que llega después pinte
            // recién en el próximo startChat() (si no, _chatStarted seguía en true y las tarjetas
            // viejas quedaban pegadas en pantalla mientras el historial nuevo esperaba sin pintar).
            s.Append("function gxResetChat(){var h=document.getElementById('hist');if(h)Array.prototype.slice.call(h.querySelectorAll('.msg')).forEach(function(m){h.removeChild(m)});");
            s.Append("var ws=document.getElementById('welcomeScreen');if(ws)ws.style.display='';");
            s.Append("var g=document.getElementById('ctxGate');if(g){g.className='';g.style.display='';}");
            s.Append("var inp=document.getElementById('inparea');if(inp)inp.style.display='none';");
            s.Append("busy=false;setBusy(false);var t=document.getElementById('txt');if(t)t.value='';");
            s.Append("var tb=document.getElementById('thinkBubble');if(tb)tb.className='thinking';");
            s.Append("var b=document.getElementById('startChatBtn');if(b){b.disabled=true;b.className='';b.textContent=(_cfg.labels&&_cfg.labels.generatingContext)||'Generando contexto\\u2026'}");
            s.Append("_chatStarted=false;_pendingHistory=null;_ctxReady=false;_firstMsg=null;_pendingAgentMsgs=[];jsPost('chatReset',{})}");

            // Context progress
            s.Append("function gxContextProgress(detail,done){");
            s.Append("log('gxCtxProgress:'+detail+' done='+(!!done));");
            // Sin el chequeo de _chatStarted, un refresco de contexto en SEGUNDO PLANO (Refresh() por
            // tiempo, no el build inicial) volvía a mostrar el gate "Iniciar chat" ENCIMA de una
            // conversación ya en curso — el usuario lo veía aparecer en medio del chat sin haber hecho
            // nada. Si el chat ya arrancó, solo actualizar el estado interno, sin tocar la UI.
            s.Append("if(_chatStarted){_ctxReady=true;return}");
            s.Append("var g=document.getElementById('ctxGate');if(g)g.className='';");
            s.Append("var n=document.getElementById('ctxNews');if(n)n.textContent=detail;");
            s.Append("if(done){_ctxReady=true;var b=document.getElementById('startChatBtn');");
            s.Append("if(b){b.disabled=false;b.className='ready';b.textContent=(_cfg.labels&&_cfg.labels.startChat)||'Iniciar chat'}}}");

            // Welcome gate
            s.Append("function startChat(){if(!_ctxReady)return;");
            s.Append("var g=document.getElementById('ctxGate');if(g)g.className='hidden';");
            s.Append("var inp=document.getElementById('inparea');if(inp)inp.style.display='block';");
            s.Append("var ws=document.getElementById('welcomeScreen');if(ws)ws.style.display='none';");
            s.Append("if(_pendingHistory){try{var items=JSON.parse(_pendingHistory);if(items&&items.length){var h=document.getElementById('hist');Array.prototype.slice.call(h.querySelectorAll('.msg')).forEach(function(m){h.removeChild(m)});items.forEach(function(m){addMsg(m.role,m.text,m.aj||null,false,null,m.ts||null)})}}catch(e){}_pendingHistory=null}");
            s.Append("else if(_firstMsg){addMsg('a',_firstMsg,null)}_firstMsg=null;_chatStarted=true;");
            s.Append("if(_pendingAgentMsgs.length){_pendingAgentMsgs.forEach(function(pj){renderPhaseMessage(pj)});_pendingAgentMsgs=[]}");
            // Aviso real a C# (pedido explícito del usuario, 2026-07-29): antes _chatStarted era
            // puramente visual, el motor de agentes de fondo no se enteraba nunca de este clic.
            s.Append("adjustHistTop();jsPost('chatStarted',{});}");

            // Confirm plan result
            s.Append("function handleConfirmResult(ok,txt){if(txt)addMsg('a',txt,null)}");

            // Init
            s.Append("function gxGetSel(){var t=document.getElementById('txt');if(!t)return'';return t.value.substring(t.selectionStart,t.selectionEnd)}");
s.Append("function gxPaste(s){var t=document.getElementById('txt');if(!t||!s)return;var p=t.selectionStart,e=t.selectionEnd;t.value=t.value.substring(0,p)+s+t.value.substring(e);var np=p+s.length;t.selectionStart=t.selectionEnd=np;t.focus()}");
s.Append("function gxCut(){var t=document.getElementById('txt');if(!t)return'';var s=t.value.substring(t.selectionStart,t.selectionEnd);t.value=t.value.substring(0,t.selectionStart)+t.value.substring(t.selectionEnd);t.focus();return s}");
s.Append("setTimeout(scaleLogo,200);");
            s.Append("function scaleLogo(){var ws=document.getElementById('welcomeScreen');if(!ws||ws.style.display==='none')return;");
            s.Append("var wrap=document.getElementById('logoWrap');if(!wrap)return;");
            s.Append("var aw=ws.clientWidth-16,ah=ws.clientHeight-16;");
            s.Append("var lw=wrap.scrollWidth,lh=wrap.scrollHeight;if(lw<=0||lh<=0)return;var s=Math.min(aw/lw,ah/lh,1);");
            s.Append("if(s<1){wrap.style.msTransform='scale('+s+')'}else{wrap.style.msTransform=''}");
            s.Append("}");
            s.Append("populateModels(INLINE_MODELS);restoreModel();");
            s.Append("window.setInterval(scaleLogo,2000);");
            s.Append("var _dotAnim=0;window.setInterval(function(){_dotAnim=(_dotAnim+1)%3;for(var i=0;i<3;i++){var d=document.getElementById('dot'+(i+1));if(d)d.style.opacity=i===_dotAnim?'1':'0.2'}},300);");
            s.Append("try{window.external.ProcessMessage('{\"type\":\"htmlReady\"}')}catch(e){}");
            s.Append("window.onload=function(){try{window.external.ProcessMessage('{\"type\":\"htmlReady\"}')}catch(e){}}");
            s.Append("</script></body></html>");

            return s.ToString();
        }
    }
}
