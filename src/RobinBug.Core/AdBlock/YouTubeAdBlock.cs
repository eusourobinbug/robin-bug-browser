namespace RobinBug.Core.AdBlock;

/// <summary>
/// Remoção de anúncios do YouTube. Os anúncios de vídeo do YouTube vêm do PRÓPRIO youtube.com dentro
/// da resposta do player, então bloquear domínios não basta. Este script roda antes dos scripts da
/// página (AddScriptToExecuteOnDocumentCreated) e:
///  1) tira os campos de anúncio (adPlacements, playerAds, adSlots, adBreakHeartbeatParams) de toda
///     resposta do player — em JSON.parse, Response.json/text (fetch) e ytInitialPlayerResponse;
///  2) se mesmo assim um anúncio começar (".ad-showing"), silencia, pula para o fim e clica em "Pular";
///  3) esconde banners, anúncios do feed/busca, "masthead" e o aviso anti-bloqueador.
/// O YouTube muda isso com frequência: se parar de funcionar, atualize este script.
/// </summary>
public static class YouTubeAdBlock
{
    /// <summary>Regras de rede extras para o YouTube (rastreamento/estatísticas de anúncio).</summary>
    public const string NetworkRules = """
! Robin Bug — YouTube
||youtube.com/api/stats/ads$xhr,image,ping
||youtube.com/pagead/$xhr,image,script,subdocument,ping
||youtube.com/ptracking$xhr,image,ping
||youtube.com/get_midroll_$xhr
||youtube.com/youtubei/v1/log_event?*adformat$xhr,ping
||googleads.g.doubleclick.net^
||static.doubleclick.net/instream/
||youtube.com/api/stats/qoe?*adformat$xhr,ping
""";

    public const string Script = """
(function(){
var h=location.hostname;
if(!/(^|\.)youtube\.com$|(^|\.)youtube-nocookie\.com$/.test(h))return;
if(window.__rbYt)return;window.__rbYt=1;
var KEYS=['adPlacements','playerAds','adSlots','adBreakHeartbeatParams','adPlacementConfig'];
var removed=0;
function prune(o,depth){
  if(!o||typeof o!=='object'||depth>6)return o;
  try{
    for(var i=0;i<KEYS.length;i++){if(Object.prototype.hasOwnProperty.call(o,KEYS[i])){delete o[KEYS[i]];removed++;}}
    if(o.playerResponse)prune(o.playerResponse,depth+1);
    if(o.response)prune(o.response,depth+1);
    if(Array.isArray(o)){for(var j=0;j<o.length&&j<8;j++)prune(o[j],depth+1);}
    if(o.onResponseReceivedEndpoints&&Array.isArray(o.onResponseReceivedEndpoints)){
      o.onResponseReceivedEndpoints.forEach(function(e){try{var a=e.appendContinuationItemsAction||e.reloadContinuationItemsCommand;if(a&&a.continuationItems)a.continuationItems=a.continuationItems.filter(function(it){return !(it.adSlotRenderer||(it.richItemRenderer&&it.richItemRenderer.content&&it.richItemRenderer.content.adSlotRenderer));});}catch(e){}});
    }
  }catch(e){}
  return o;
}
window.__rbYtStats=function(){return {removed:removed,skipped:skipped};};
// 1a) JSON.parse
var _parse=JSON.parse;
JSON.parse=function(){var r=_parse.apply(this,arguments);return prune(r,0);};
// 1b) fetch -> Response.json / text (youtubei/v1/player, next, browse, search)
var _json=Response.prototype.json;
Response.prototype.json=function(){var u=this.url||'';return _json.apply(this,arguments).then(function(r){return /youtubei\/v1\//.test(u)?prune(r,0):r;});};
var _text=Response.prototype.text;
Response.prototype.text=function(){var u=this.url||'';return _text.apply(this,arguments).then(function(t){
  if(!/youtubei\/v1\/(player|next|reel)/.test(u)||t.indexOf('adPlacements')<0&&t.indexOf('playerAds')<0)return t;
  try{return JSON.stringify(prune(_parse(t),0));}catch(e){return t;}});};
// 1c) objetos iniciais embutidos na página
['ytInitialPlayerResponse','ytInitialData','playerResponse'].forEach(function(name){
  var v;try{Object.defineProperty(window,name,{configurable:true,get:function(){return v;},set:function(x){v=prune(x,0);}});}catch(e){}
});
// 2) plano B: anúncio que escapou é pulado
var skipped=0;
function tick(){
  try{
    var p=document.querySelector('#movie_player,.html5-video-player');
    if(p&&p.classList.contains('ad-showing')){
      var v=p.querySelector('video');
      if(v){v.muted=true;if(isFinite(v.duration)&&v.duration>0){v.currentTime=v.duration;}v.playbackRate=16;}
      var b=document.querySelector('.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button-container button');
      if(b)b.click();
      skipped++;
    }
    var o=document.querySelector('.ytp-ad-overlay-close-button');if(o)o.click();
    // aviso "bloqueadores de anúncios não são permitidos": fecha e retoma o vídeo
    var enf=document.querySelector('ytd-enforcement-message-view-model');
    if(enf){var dlg=enf.closest('tp-yt-paper-dialog');if(dlg)dlg.remove();var bd=document.querySelector('tp-yt-iron-overlay-backdrop');if(bd)bd.remove();var vv=document.querySelector('#movie_player video');if(vv&&vv.paused)vv.play();}
  }catch(e){}
}
setInterval(tick,300);
// 3) cosmético
var css='#masthead-ad,#player-ads,#panels ytd-ads-engagement-panel-content-renderer,ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ytd-banner-promo-renderer,ytd-statement-banner-renderer,ytd-promoted-sparkles-web-renderer,ytd-promoted-video-renderer,ytd-display-ad-renderer,ytd-compact-promoted-video-renderer,ytd-companion-slot-renderer,ytd-action-companion-ad-renderer,ytd-player-legacy-desktop-watch-ads-renderer,ytd-search-pyv-renderer,ytd-rich-item-renderer:has(ytd-ad-slot-renderer),ytd-rich-section-renderer:has(ytd-statement-banner-renderer),.ytp-ad-overlay-container,.ytp-ad-overlay-slot,.ytp-ad-progress-list,ytm-promoted-sparkles-web-renderer,ytm-companion-ad-renderer,ad-slot-renderer,tp-yt-paper-dialog:has(ytd-enforcement-message-view-model){display:none!important}';
function addCss(){var r=document.head||document.documentElement;if(!r)return false;var s=document.createElement('style');s.textContent=css;r.appendChild(s);return true;}
if(!addCss()){var mo=new MutationObserver(function(){if(addCss())mo.disconnect();});mo.observe(document,{childList:true,subtree:true});}
})();
""";
}
