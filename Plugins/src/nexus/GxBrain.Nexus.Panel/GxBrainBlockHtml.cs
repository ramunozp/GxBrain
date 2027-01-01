using GxBrain.Core.Formatting;

namespace GxBrain.Nexus.Panel
{
    /// <summary>
    /// Vista HTML de los bloques de <see cref="GxBrainBlocks"/> en el chat del panel. La conversión de
    /// markdown vive en JS (renderMd), así que aquí están el pre-paso en ES5 (gxbPre) y su CSS.
    /// El panel solo tiene tema oscuro.
    /// </summary>
    internal static class GxBrainBlockHtml
    {
        public const string Css =
            ".gxb{margin:8px 0;padding:8px 12px;border-radius:6px;overflow-x:auto;color:#cdd6f4}" +
            ".gxb-action{border-left:4px solid #5EE6F0;background:#0b1a20}" +
            ".gxb-banner{font-size:12px;font-weight:700;letter-spacing:.5px;color:#5EE6F0;margin-bottom:4px}" +
            ".gxb-step{font-size:12px;padding:2px 0 2px 20px;text-indent:-20px}" +
            ".gxb-ic{display:inline-block;width:20px;text-indent:0}" +
            ".gxb-working .gxb-ic{color:#f9e2af}.gxb-done .gxb-ic{color:#a6e3a1}.gxb-failed .gxb-ic{color:#f38ba8}" +
            ".gxb-title{font-weight:700;margin-bottom:6px}" +
            ".gxb-answer{border-left:4px solid #9CC3FF;background:#1b1e2f}.gxb-answer>.gxb-title{color:#9CC3FF}" +
            ".gxb-question{border-left:6px double #F4C77B;background:#242019}.gxb-question>.gxb-title{color:#F4C77B}" +
            ".gxb-thinking{border-left:2px dashed #6c7086;color:#9399b2;font-style:italic;font-size:12px}";

        /// <summary>Funciones ES5 (IE11). Usan escHtml y renderMd, definidas en la misma página.</summary>
        public const string Script =
            "var GXB_BANNER='" + GxBrainBlocks.ActionBanner + "';var GXB_ACTION='" + GxBrainBlocks.ActionRail + "';" +
            "var GXB_WORKING='" + GxBrainBlocks.StepWorking + "';var GXB_DONE='" + GxBrainBlocks.StepDone + "';var GXB_FAILED='" + GxBrainBlocks.StepFailed + "';" +
            "var GXB_KINDS={" +
                "answer:{head:/^┏━+\\s*(.*)$/,rail:'" + GxBrainBlocks.AnswerRail + "',end:'┗'}," +
                "question:{head:/^╔═+\\s*(.*)$/,rail:'" + GxBrainBlocks.QuestionRail + "',end:'╚'}," +
                "thinking:{head:/^┌┄+\\s*(.*)$/,rail:'" + GxBrainBlocks.ThinkingRail + "',end:'└┄'}};" +
            JsFunctions;

        private const string JsFunctions = @"
function gxbTrim(l){return String(l).replace(/^\s+|\s+$/g,'')}
// Las líneas del bloque de acción llegan con cita markdown delante (signo mayor y espacio): se quita para reconocerlas
function gxbUnq(l){return gxbTrim(String(l).replace(/^\s*>\s?/,''))}
// true si la línea abre o cierra un bloque de código (cantidad impar de ```)
function gxbToggles(l){return String(l).split('```').length%2===0}
function gxbHead(line){
  var t=gxbTrim(line);
  var q=gxbUnq(line);
  if(q.indexOf(GXB_BANNER)===0)return{type:'action',title:gxbTrim(q.substring(GXB_BANNER.length).replace(/^\s*▸/,''))};
  for(var k in GXB_KINDS){var m=GXB_KINDS[k].head.exec(t);if(m)return{type:k,title:gxbTrim(m[1])}}
  return null;
}
function gxbStrip(line,rail){return String(line).replace(new RegExp('^\\s*'+rail+' {0,2}'),'')}
function gxbInline(t){return escHtml(t).replace(/`([^`]+)`/g,'<code>$1</code>').replace(/\*\*(.+?)\*\*/g,'<strong>$1</strong>')}
function gxbAction(lines,i,head){
  var h='<div class=""gxb gxb-action""><div class=""gxb-banner"">GXBRAIN EN ACCIÓN'+(head.title?' ▸ '+gxbInline(head.title):'')+'</div>';
  var j=i+1;
  for(;j<lines.length;j++){
    var t=gxbUnq(lines[j]);
    if(t.charAt(0)!==GXB_ACTION||t.indexOf(GXB_BANNER)===0)break;
    var step=gxbTrim(t.substring(1));
    if(!step)continue;
    var icon=step.charAt(0);
    var cls=icon===GXB_WORKING?'gxb-working':icon===GXB_DONE?'gxb-done':icon===GXB_FAILED?'gxb-failed':'';
    if(cls)step=gxbTrim(step.substring(1));else icon='';
    h+='<div class=""gxb-step '+cls+'""><span class=""gxb-ic"">'+icon+'</span> '+gxbInline(step)+'</div>\n';
  }
  return{html:h+'</div>',next:j};
}
// Línea en blanco sin riel: sigue dentro del bloque solo si después viene riel, cierre o código
function gxbContinues(lines,j,kind){
  for(;j<lines.length;j++){
    var t=gxbTrim(lines[j]);
    if(t)return t.charAt(0)===kind.rail||t.indexOf(kind.end)===0||t.indexOf('```')===0;
  }
  return false;
}
function gxbFenceAhead(lines,j,rail){
  for(;j<lines.length;j++){if(gxbTrim(gxbStrip(lines[j],rail)).indexOf('```')===0)return true}
  return false;
}
function gxbRailed(lines,i,head){
  var kind=GXB_KINDS[head.type],body=[],code=false,railedCode=false,j=i+1;
  for(;j<lines.length;j++){
    var raw=lines[j].replace(/\r$/,''),t=gxbTrim(raw);
    if(code){
      if(t.indexOf(kind.end)===0&&!gxbFenceAhead(lines,j,kind.rail)){j++;break}
      var c=railedCode?gxbStrip(raw,kind.rail):raw;
      body.push(c);
      if(gxbToggles(c))code=false;
      continue;
    }
    if(t.indexOf(kind.end)===0){j++;break}
    var railed=t.charAt(0)===kind.rail,text=railed?gxbStrip(raw,kind.rail):raw;
    if(gxbToggles(text)){code=true;railedCode=railed;body.push(text);continue}
    if(railed){body.push(text);continue}
    if(!t&&gxbContinues(lines,j,kind)){body.push('');continue}
    break;
  }
  if(code)body.push('```');
  var title=head.type==='question'?'Pregunta para ti':(head.title||(head.type==='thinking'?'pensando':''));
  var h='<div class=""gxb gxb-'+head.type+'"">'+(title?'<div class=""gxb-title"">'+gxbInline(title)+'</div>':'');
  return{html:h+renderMd(body.join('\n'))+'</div>',next:j};
}
// Reemplaza cada bloque por un marcador __GXBn__ y deja su HTML en out. Sin bloques devuelve el texto intacto.
function gxbPre(s,out){
  var lines=String(s).split('\n'),res=[],code=false,found=out.length,i=0;
  while(i<lines.length){
    var head=code?null:gxbHead(lines[i]);
    if(!head){if(gxbToggles(lines[i]))code=!code;res.push(lines[i]);i++;continue}
    var block=head.type==='action'?gxbAction(lines,i,head):gxbRailed(lines,i,head);
    res.push('\n__GXB'+out.length+'__\n');
    out.push(block.html);
    i=block.next;
  }
  return out.length===found?s:res.join('\n');
}
";
    }
}
