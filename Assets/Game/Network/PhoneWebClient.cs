namespace RobaColores.Game.Network
{
    // Cliente web para el telefono. Pagina HTML5 autocontenida (sin CDN ni recursos externos).
    // El servidor la sirve en GET /; el javascript habla con /join, /state, /paint, /erase, /finish y /leave.
    public static class PhoneWebClient
    {
        public static string Html { get { return Page; } }

        const string Page = @"<!doctype html>
<html lang='es'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width, initial-scale=1, viewport-fit=cover'>
<title>Roba Colores - Tripulacion</title>
<style>
:root{
 --night:#101A2A; --deep:#0A1220; --wood:#6B4522; --wood2:#4F2D1C;
 --parch:#EBDDB5; --ink:#2A1C10; --gold:#F2C230; --red:#D8363A;
 --sea:#1C6E8C; --green:#3FAE4A;
}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
html,body{margin:0;padding:0;min-height:100%}
body{
 padding:calc(8px + env(safe-area-inset-top)) 10px calc(14px + env(safe-area-inset-bottom));
 background:
  radial-gradient(circle at 50% -10%,rgba(242,194,48,.16),transparent 55%),
  repeating-linear-gradient(90deg,#101A2A 0 46px,#0D1727 46px 48px);
 color:var(--parch);
 font-family:'Courier New',ui-monospace,monospace;
 font-weight:800;text-transform:uppercase;letter-spacing:.6px;
}
button,input{font-family:inherit;text-transform:inherit;letter-spacing:inherit}
button{cursor:pointer}
.hidden{display:none!important}
#app{max-width:560px;margin:0 auto}

.top{
 border:4px solid #000;outline:3px solid var(--gold);outline-offset:2px;
 background:linear-gradient(180deg,var(--wood) 0 45%,var(--wood2) 45% 100%);
 padding:10px 12px;margin-bottom:12px;text-align:center;
 box-shadow:5px 5px 0 #000;
}
.logo{font-size:24px;font-weight:900;color:var(--gold);text-shadow:2px 2px 0 #000,4px 4px 0 rgba(0,0,0,.45)}
.logo .mark{color:var(--parch);margin-right:6px}
.sub{font-size:10px;color:#F3E3B8;margin-top:4px;letter-spacing:1.4px;opacity:.9}

.card{
 background:
  repeating-linear-gradient(0deg,rgba(90,55,20,.05) 0 3px,transparent 3px 6px),
  radial-gradient(circle at 15% 20%,#F6EAC8 0,#EBDDB5 60%,#D6BE84 100%);
 color:var(--ink);
 border:4px solid #000;outline:3px solid var(--gold);outline-offset:2px;
 box-shadow:5px 5px 0 #000;
 padding:16px 14px;
 clip-path:polygon(0 2%,5% 0,12% 2%,20% 0,28% 2%,37% 0,46% 2%,55% 0,64% 2%,73% 0,82% 2%,91% 0,100% 2%,98% 12%,100% 24%,98% 36%,100% 48%,98% 61%,100% 74%,98% 86%,100% 100%,91% 98%,82% 100%,73% 98%,64% 100%,55% 98%,46% 100%,37% 98%,28% 100%,19% 98%,10% 100%,0 98%,2% 86%,0 74%,2% 61%,0 48%,2% 36%,0 24%,2% 12%);
}
.wantedTop{text-align:center;font-size:12px;letter-spacing:4px;border-bottom:3px double var(--ink);padding-bottom:6px}
h1,h2{margin:8px 0;font-weight:900;line-height:1.05}
h1{font-size:28px;text-align:center}
h2{font-size:24px;text-align:center}
p{margin:8px 0;line-height:1.35}
.hint{font-size:11px;text-align:center;color:#5B4327}
label{display:block;font-size:12px;margin:12px 0 5px;font-weight:900}
input{
 width:100%;padding:12px;font-size:16px;color:var(--ink);background:#FFF6DC;
 border:3px solid #000;box-shadow:inset 2px 2px 0 rgba(0,0,0,.18);
}
input:focus{outline:3px solid var(--gold);outline-offset:1px}
button{
 border:3px solid #000;box-shadow:3px 3px 0 #000;color:var(--ink);
 background:var(--parch);font-size:13px;font-weight:900;padding:11px 10px;
}
button:active{transform:translate(2px,2px);box-shadow:1px 1px 0 #000}
button:disabled{opacity:.45;cursor:not-allowed}
.gold{background:var(--gold);color:#241703}
.big{width:100%;margin-top:16px;font-size:17px;min-height:56px}
.status{
 min-height:24px;padding:7px 9px;margin-top:10px;font-size:11px;
 background:#FFF4D2;color:var(--ink);border-left:5px solid var(--gold);
}
.status:empty{border-left-color:transparent;background:transparent}

.crew{display:grid;grid-template-columns:repeat(2,1fr);gap:7px}
.crewCard{
 display:flex;align-items:center;gap:7px;min-height:58px;padding:6px;
 background:#E3CFA0;text-align:left;
}
.crewCard.sel{background:var(--gold);outline:3px solid #000;outline-offset:-6px}
.crewCard.taken{opacity:.42;text-decoration:line-through}
.face{
 width:32px;height:32px;flex:0 0 32px;display:grid;place-items:center;
 border:3px solid #000;box-shadow:inset -5px -5px 0 rgba(0,0,0,.22),inset 5px 5px 0 rgba(255,255,255,.3);
 color:#FFF;font-size:15px;text-shadow:1px 1px 0 #000;
}
.crewName{font-size:11px;line-height:1.15}

.bar{display:grid;grid-template-columns:1fr 1fr;gap:8px;margin-bottom:8px}
.gauge{
 border:3px solid #000;background:linear-gradient(180deg,var(--wood),var(--wood2));
 box-shadow:3px 3px 0 #000;padding:7px 8px;text-align:center;
}
.cap{display:block;font-size:10px;color:#F3D98A;letter-spacing:2px}
.gauge strong{display:block;font-size:23px;color:var(--gold);text-shadow:2px 2px 0 #000}
.gauge strong.danger{color:#FF6B5E;animation:blink .7s steps(2,end) infinite}
@keyframes blink{50%{opacity:.45}}

.lock{background:var(--red);color:#FFF;border:3px solid #000;padding:9px;text-align:center;font-size:12px;margin-bottom:8px;box-shadow:3px 3px 0 #000}
.waiting{
 border:4px solid #000;background:linear-gradient(180deg,#18314C,#0F2138);
 box-shadow:4px 4px 0 #000;padding:16px 12px;text-align:center;margin-bottom:10px;
}
.compass{
 width:62px;height:62px;margin:0 auto 8px;border:4px solid var(--gold);border-radius:50%;
 display:grid;place-items:center;color:var(--gold);font-size:30px;
 animation:spin 8s linear infinite;
}
@keyframes spin{to{transform:rotate(360deg)}}
.waiting h2{color:var(--gold);font-size:20px}
.waiting p{font-size:11px;color:#D8E6F2}
.crewList{display:flex;flex-wrap:wrap;gap:5px;justify-content:center;margin-top:10px}
.sailor{border:2px solid var(--gold);background:#0A1B2E;color:#F4E7C2;padding:5px 7px;font-size:10px}
.sailor.you{background:var(--gold);color:#241703}
.sailor.off{opacity:.45;text-decoration:line-through}
.voyage{
 border:3px solid #000;background:linear-gradient(180deg,#6B4522 0 42%,#3B2418 42% 100%);
 box-shadow:4px 4px 0 #000;padding:9px 10px;margin-bottom:10px;
}
.voyageHead{display:flex;justify-content:space-between;align-items:baseline;gap:8px;color:#F3D98A;font-size:10px;letter-spacing:1px}
.voyageHead b{color:var(--gold);font-size:13px}
.voyagePhase{font-size:16px;color:var(--parch);margin:5px 0 7px}
.turnStrip{display:flex;gap:4px;flex-wrap:wrap;margin-bottom:7px}
.turn{
 display:flex;align-items:center;gap:4px;border:2px solid #000;background:#E3CFA0;
 color:var(--ink);padding:3px 5px;font-size:9px;
}
.turn.now{background:var(--gold);outline:2px solid #FFF3C4;outline-offset:-4px}
.turn.off{opacity:.45}
.turn .pip{width:11px;height:11px;border:2px solid #000;box-shadow:inset -3px -3px 0 rgba(0,0,0,.3)}
.turnActions{margin:7px 0}
.pathChoices{display:flex;gap:6px;flex-wrap:wrap}
.pathChoices button{flex:1;min-width:90px;min-height:42px;font-size:11px;background:#E3CFA0;color:var(--ink)}
.voyageRow{display:flex;justify-content:space-between;gap:8px;font-size:10px;color:#F3D98A;margin-top:4px}
.voyageRow span:last-child{color:var(--parch);text-align:right}
.diceBox{display:flex;align-items:center;justify-content:flex-end;gap:8px}
.dice3d{width:42px;height:42px;perspective:220px;flex:0 0 auto}
.diceCube{position:relative;width:100%;height:100%;transform-style:preserve-3d;transition:transform .55s cubic-bezier(.2,.8,.3,1)}
.diceCube.rolling{animation:diceShake .55s ease-in-out}
@keyframes diceShake{0%{filter:brightness(1)}45%{filter:brightness(1.8)}100%{filter:brightness(1)}}
.diceCube .df{
 position:absolute;inset:0;display:grid;place-items:center;border:2px solid #000;
 background:#F4EFE0;color:#241703;font:bold 15px/1 monospace;
 box-shadow:inset -4px -4px 0 rgba(0,0,0,.22);
}
.diceCube .f1{transform:translateZ(21px)}
.diceCube .f2{transform:rotateY(90deg) translateZ(21px)}
.diceCube .f3{transform:rotateX(90deg) translateZ(21px)}
.diceCube .f4{transform:rotateX(-90deg) translateZ(21px)}
.diceCube .f5{transform:rotateY(-90deg) translateZ(21px)}
.diceCube .f6{transform:rotateY(180deg) translateZ(21px)}
.logLines{margin-top:6px;border-top:2px dashed rgba(243,217,138,.4);padding-top:5px;font-size:9px;color:#D8C59A;line-height:1.4}
.logLines div{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.figWrap{display:flex;align-items:center;gap:10px;margin-top:7px;border-top:2px dashed rgba(243,217,138,.4);padding-top:7px}
.figGrid{display:grid;gap:1px;--fc:5px;background:#22160D;border:2px solid #000;padding:2px;flex:0 0 auto}
.figCell{width:var(--fc);height:var(--fc);border:0;padding:0;font-size:0;background:transparent}
.figCell.ink{box-shadow:inset 0 0 0 1px rgba(0,0,0,.3)}
.figNote{font-size:9px;color:#F3D98A;line-height:1.4}
.voyageActions{display:grid;grid-template-columns:1fr 1fr;gap:8px;margin-top:8px}
.voyageActions button{min-height:38px;font-size:10px}
.abandonBtn{background:var(--red);color:#FFF}
.lostOverlay{position:fixed;inset:0;z-index:10;background:rgba(6,12,24,.95);display:grid;place-items:center;padding:18px}

.boardWrap{
 background:#E9D7A6;border:4px solid #000;outline:3px solid var(--gold);outline-offset:2px;
 box-shadow:4px 4px 0 #000;padding:8px;margin-bottom:10px;overflow:hidden;
}
.boardTitle{font-size:11px;text-align:center;color:#5B4327;margin-bottom:6px;letter-spacing:2px}
.board{
 display:grid;gap:2px;width:max-content;margin:0 auto;
 --cell:30px;padding:4px;background:#22160D;border:4px solid #000;
 image-rendering:pixelated;touch-action:none;
}
.cell{
 width:var(--cell);height:var(--cell);min-width:0;min-height:0;padding:0;
 border:2px solid #000;box-shadow:none;border-radius:0;font-size:0;
 background:repeating-linear-gradient(135deg,#6B4522 0 5px,#5A381B 5px 10px);
}
.cell.empty:hover{background:repeating-linear-gradient(135deg,#8B5A2B 0 5px,#6B4522 5px 10px)}
.cell.paint{border-color:#0C0A08;box-shadow:inset 4px 4px 0 rgba(255,255,255,.32),inset -5px -5px 0 rgba(0,0,0,.3)}

.paintDesk{
 border:3px solid #000;background:linear-gradient(180deg,var(--wood),var(--wood2));
 box-shadow:4px 4px 0 #000;padding:9px;
}
.deskHead{display:flex;justify-content:space-between;font-size:10px;color:#F3D98A;margin-bottom:7px}
.palette{display:grid;grid-template-columns:repeat(4,1fr);gap:6px}
.swatch{
 min-height:60px;padding:5px 2px;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:3px;
 background:#E3CFA0;font-size:9px;
}
.swatch.sel{background:var(--gold);outline:3px solid #000;outline-offset:-6px}
.chip{width:26px;height:26px;border:3px solid #000;box-shadow:inset -5px -5px 0 rgba(0,0,0,.3),inset 5px 5px 0 rgba(255,255,255,.35)}
.cnt{font-size:9px;color:#3B2614}
.cnt b{color:#8E1B1B}
.actions{display:grid;grid-template-columns:1fr 1.4fr;gap:7px;margin-top:8px}
.tool{background:#D9C59A}
.tool.on{background:var(--red);color:#FFF}
.finish{font-size:15px;min-height:52px}
.link{display:block;width:100%;margin-top:8px;background:transparent;border:0;box-shadow:none;color:#F3D98A;text-decoration:underline;font-size:11px;padding:6px}
.link:active{transform:none}

.overlay{position:fixed;inset:0;z-index:9;background:rgba(6,12,24,.94);display:grid;place-items:center;padding:16px}
.result{width:100%;max-width:430px;text-align:center}
.resultIcon{font-size:50px;color:var(--gold);text-shadow:3px 3px 0 #000}
#resultTitle.win{color:#1E7A2C}
#resultTitle.lose{color:#9E1D22}
#resultText{font-size:12px}
.resultActions{display:grid;grid-template-columns:1fr 1fr;gap:8px;margin-top:14px}
.resultActions button{min-height:52px;font-size:12px}
.resultActions button:only-child{grid-column:1/-1}
@media (max-width:360px){.logo{font-size:20px}.crew{grid-template-columns:1fr}.gauge strong{font-size:19px}}
@media (prefers-reduced-motion:reduce){*{animation:none!important}}
</style>
</head>
<body>
<div id='app'>
 <div class='top'>
  <div class='logo'><span class='mark'>☠</span>ROBA COLORES</div>
  <div class='sub'>CUADERNO DE BITÁCORA · PANTALLA COMPARTIDA</div>
 </div>

 <section id='join' class='card'>
  <div class='wantedTop'>SE BUSCA · TRIPULACIÓN</div>
  <h1>ÚNETE AL BARCO</h1>
  <p class='hint'>La figura de referencia está en la pantalla grande. Aquí pintas tu propia cuadrícula.</p>
  <form id='joinForm'>
   <label for='name'>NOMBRE DE PIRATA</label>
   <input id='name' type='text' maxlength='18' autocomplete='off' placeholder='Escribe tu nombre'>
   <label>ELIGE TU PERSONAJE</label>
   <div id='characters' class='crew'></div>
   <button id='joinBtn' class='gold big' type='submit'>UNIRSE ⚓</button>
  </form>
  <p id='joinStatus' class='status'></p>
 </section>

 <section id='game' class='hidden'>
  <div class='voyage'>
   <div class='voyageHead'><b id='mapName'>ROBA COLORES</b><span id='modeName'>SIMULTÁNEO</span></div>
   <div id='phaseName' class='voyagePhase'>EN LA SALA</div>
   <div id='turnStrip' class='turnStrip'></div>
   <div id='turnActions' class='turnActions hidden'>
    <button id='rollBtn' class='gold big hidden'>TIRAR DADO ⚄</button>
    <div id='pathChoices' class='pathChoices hidden'></div>
   </div>
   <div class='voyageRow'><span>ÚLTIMO DADO</span><span class='diceBox'><span id='diceText'>—</span><div id='dice3d' class='dice3d'><div id='diceCube' class='diceCube'><div class='df f1'>1</div><div class='df f2'>2</div><div class='df f3'>3</div><div class='df f4'>4</div><div class='df f5'>☠</div><div class='df f6'>⏱</div></div></div></span></div>
   <div class='voyageRow'><span>TU POSICIÓN</span><span id='posText'>—</span></div>
   <div id='logLines' class='logLines'></div>
   <div id='figWrap' class='figWrap hidden'>
    <div id='figGrid' class='figGrid'></div>
    <div class='figNote'>FIGURA DE LA PANTALLA GRANDE<br>Cópiala en tu lienzo.</div>
   </div>
   <div class='voyageActions'>
    <button id='reconnectBtn' class='tool'>RECONECTAR</button>
    <button id='abandonBtn' class='abandonBtn'>ABANDONAR</button>
   </div>
  </div>
  <div class='bar'>
   <div class='gauge'><span class='cap'>TIEMPO</span><strong id='timer'>--:--</strong></div>
   <div class='gauge'><span class='cap'>RETO</span><strong id='badge'>SALA</strong></div>
  </div>
  <div id='lock' class='lock hidden'>⛔ HAS PERDIDO TIEMPO · VUELVE A PINTAR</div>
  <div id='waiting' class='waiting'>
   <div class='compass'>✦</div>
   <h2>ESPERANDO AL CAPITÁN</h2>
   <p id='waitText'>Cuando empiece el reto, mira la pantalla grande para copiar la figura.</p>
   <div id='crewList' class='crewList'></div>
  </div>
  <div id='boardWrap' class='boardWrap hidden'>
   <div class='boardTitle'>TU LIENZO · TOCA O ARRASTRA</div>
   <div id='board' class='board'></div>
  </div>
  <div class='paintDesk'>
   <div class='deskHead'><span>CAJAS DE PINTURA</span><span id='paletteHint'>ELIGE UN COLOR</span></div>
   <div id='palette' class='palette'></div>
   <div class='actions'>
    <button id='eraseBtn' class='tool'>✖ BORRAR</button>
    <button id='finishBtn' class='gold finish'>TERMINAR ✓</button>
   </div>
   <p id='status' class='status'></p>
   <button id='leaveBtn' class='link'>ABANDONAR LA SALA</button>
  </div>
 </section>
</div>

<div id='result' class='overlay hidden'>
 <div class='card result'>
  <div class='resultIcon'>☠</div>
  <h2 id='resultTitle'>TESORO</h2>
  <p id='resultText'></p>
  <div class='resultActions'>
   <button id='againBtn' class='gold'>SALIR DEL BARCO</button>
  </div>
 </div>
</div>

<div id='lost' class='lostOverlay hidden'>
 <div class='card result'>
  <div class='resultIcon'>⚓</div>
  <h2 id='lostTitle'>PUESTO GUARDADO</h2>
  <p id='lostText'>Saliste de la partida, pero tu sitio y lo que pintaste siguen aquí.</p>
  <div class='resultActions'>
   <button id='resumeBtn' class='gold'>VOLVER A UNIRME</button>
   <button id='lostHomeBtn' class='tool'>IR AL INICIO</button>
  </div>
 </div>
</div>

<script>
var CHARACTERS=['Grumete','Oso Marinero','Pulpo Bucanero','Capitan Brujula','Pirata Pixel','Arquera del Mar'];
var CHAR_COLORS=['#D8363A','#F08A24','#8E44AD','#F2C230','#3FAE4A','#1C6E8C'];
var CHAR_INITIALS=['G','O','P','C','P','A'];
var CATEGORIES=['Partes del cuerpo','Frutas y verduras','Accesorios de ropa','Animales','Profesiones','Deportes','Astronomia'];
var DEFAULT_COLORS=['#D8363A','#F08A24','#F2D335','#3FAE4A','#3B82D6','#8E44AD','#2B2B33','#F4EFE0'];
var DEFAULT_NAMES=['Rojo','Naranja','Amarillo','Verde','Azul','Morado','Negro','Blanco'];
var DICE_ROT=['rotateX(-16deg) rotateY(-22deg)','rotateX(-16deg) rotateY(-90deg)','rotateX(-90deg) rotateY(-18deg)','rotateX(90deg) rotateY(-18deg)','rotateX(-16deg) rotateY(90deg)','rotateX(-16deg) rotateY(180deg)'];
var STORE_KEY='robaColoresPhoneId';
var TOKEN_KEY='robaColoresToken', NAME_KEY='robaColoresName', CHAR_KEY='robaColoresChar';
var token='', savedName='', savedChar=-1;
var id=-1, pollTimer=null, pollDelay=250, busy=false, joinBusy=false, actionBusy=false, finished=false, resultShown=false, resultSeenForWaiting=false;
var selected=-1, eraseMode=false, gridW=0, gridH=0, taken=[], nameMap={};
var paintQueue=[], lastKey='', painting=false;

function el(x){return document.getElementById(x);}
function show(x){el(x).classList.remove('hidden');}
function hide(x){el(x).classList.add('hidden');}
function setStatus(t){el('status').textContent=t||'';}
function setJoinStatus(t){el('joinStatus').textContent=t||'';}

function buildCharacters(){
 var crew=el('characters'); crew.textContent='';
 for(var i=0;i<CHARACTERS.length;i++){
  var used=taken.indexOf(i)>=0;
  var b=document.createElement('button'); b.type='button';
  b.className='crewCard'+(i===selected?' sel':'')+(used?' taken':'');
  b.disabled=used;
  var face=document.createElement('span'); face.className='face';
  face.style.background=CHAR_COLORS[i]; face.textContent=CHAR_INITIALS[i];
  var nm=document.createElement('span'); nm.className='crewName'; nm.textContent=CHARACTERS[i];
  b.appendChild(face); b.appendChild(nm);
  b.onclick=function(k){return function(){selected=k;buildCharacters();};}(i);
  crew.appendChild(b);
 }
}

function buildPalette(colors,names,counts){
 var pal=el('palette'); pal.textContent='';
 var cs=colors&&colors.length===8?colors:DEFAULT_COLORS;
 var ns=names&&names.length===8&&names[0].indexOf('Color')!==0?names:DEFAULT_NAMES;
 for(var i=0;i<8;i++){
  var b=document.createElement('button'); b.type='button';
  b.className='swatch'+(i===selected&&!eraseMode?' sel':'');
  var chip=document.createElement('span'); chip.className='chip'; chip.style.background=cs[i];
  var nm=document.createElement('span'); nm.className='cname'; nm.textContent=ns[i];
  var cnt=document.createElement('span'); cnt.className='cnt'; cnt.textContent=(counts&&counts[i]!=null?counts[i]:0)+' usados';
  b.appendChild(chip); b.appendChild(nm); b.appendChild(cnt);
  b.onclick=function(k){return function(){selected=k;eraseMode=false;el('eraseBtn').classList.remove('on');setStatus('');buildPalette(cs,ns,counts);};}(i);
  pal.appendChild(b);
 }
}

function buildBoard(w,h){
 if(gridW===w&&gridH===h)return;
 gridW=w;gridH=h;
 var board=el('board'); board.textContent='';
 var avail=Math.min(window.innerWidth-24,560)-24-(w-1)*2;
 var cell=Math.max(22,Math.floor(avail/w));
 board.style.setProperty('--cell',cell+'px');
 board.style.gridTemplateColumns='repeat('+w+','+cell+'px)';
 for(var y=0;y<h;y++)for(var x=0;x<w;x++){
  var c=document.createElement('button'); c.type='button';
  c.className='cell empty'; c.dataset.x=x; c.dataset.y=y;
  c.setAttribute('aria-label','Fila '+(y+1)+' columna '+(x+1));
  board.appendChild(c);
 }
}

function post(path,obj){
 return fetch(path,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(obj)})
  .then(function(r){return r.json();})
  .catch(function(){setStatus('Sin conexion con el barco, reintentando...');return {ok:false,error:'sin conexion'};});
}

function flush(){
 if(busy||paintQueue.length===0||finished||id<0)return;
 var c=paintQueue.shift(); busy=true;
 var body={id:id,x:c.x,y:c.y,color:Math.max(0,selected)};
 var path=eraseMode?'/erase':'/paint';
 post(path,body).then(function(r){
  busy=false;
  if(r&&r.ok)setStatus(eraseMode?'Borrado.':'Pintado.');
  else if(r&&r.error)setStatus(r.error);
  pollNow(); flush();
 });
}

function queueCell(c){
 var key=c.dataset.x+','+c.dataset.y;
 if(key===lastKey)return; lastKey=key;
 paintQueue.push({x:parseInt(c.dataset.x,10),y:parseInt(c.dataset.y,10)});
 flush();
}

el('board').addEventListener('pointerdown',function(e){
 if(finished||id<0)return;
 var c=e.target; if(!c.classList||!c.classList.contains('cell'))return;
 e.preventDefault(); painting=true; queueCell(c);
});
el('board').addEventListener('pointermove',function(e){
 if(!painting||finished||id<0)return;
 var c=document.elementFromPoint(e.clientX,e.clientY);
 if(c&&c.classList&&c.classList.contains('cell'))queueCell(c);
});
window.addEventListener('pointerup',function(){if(painting){painting=false;lastKey='';pollNow();}});
window.addEventListener('pointercancel',function(){painting=false;lastKey='';});

function fmt(rem){
 var s=Math.max(0,Math.ceil(rem));
 return ('0'+Math.floor(s/60)).slice(-2)+':'+('0'+(s%60)).slice(-2);
}

function dismissResult(){
 if(el('resultTitle').textContent==='PARTIDA ABANDONADA')return;
 hide('result');finished=false;resultShown=false;resultSeenForWaiting=true;
}
function showResult(winnerId,abandoned){
 if(resultShown)return; resultShown=true; finished=true; resultSeenForWaiting=true; hide('lost');
 var title=el('resultTitle'), txt=el('resultText');
 if(abandoned){title.textContent='PARTIDA ABANDONADA';title.className='lose';txt.textContent='Un jugador cerro la partida. Nadie gano.';}
 else if(winnerId===id){title.textContent='¡TESORO CONSEGUIDO!';title.className='win';txt.textContent='Fuiste el primero en terminar la figura.';}
 else if(winnerId<0){title.textContent='SIN GANADOR';title.className='lose';txt.textContent='Se acabo el tiempo.';}
 else {title.textContent='DERROTA';title.className='lose';txt.textContent='Gano '+(nameMap[winnerId]||'otro pirata')+' (jugador '+(winnerId+1)+').';}
 show('result');
 if(!abandoned)setTimeout(dismissResult,1900);
}

function saveIdentity(r){
 id=r.id;
 if(r.token)token=r.token;
 if(!token){
  var a=new Uint8Array(16);
  if(window.crypto&&crypto.getRandomValues)crypto.getRandomValues(a);
  else for(var z=0;z<a.length;z++)a[z]=Math.floor(Math.random()*256);
  token=''; for(var q=0;q<a.length;q++)token+=('0'+a[q].toString(16)).slice(-2);
 }
 if(r.name){savedName=r.name;nameMap[id]=r.name;localStorage.setItem(NAME_KEY,r.name);}
 if(r.character!=null&&r.character>=0){savedChar=r.character;selected=r.character;localStorage.setItem(CHAR_KEY,String(r.character));}
 localStorage.setItem(STORE_KEY,String(id)); localStorage.setItem(TOKEN_KEY,token);
}

function clearIdentity(){
 localStorage.removeItem(STORE_KEY);localStorage.removeItem(TOKEN_KEY);
 localStorage.removeItem(NAME_KEY);localStorage.removeItem(CHAR_KEY);
 id=-1;token='';savedName='';savedChar=-1;selected=-1;taken=[];nameMap={};
 paintQueue=[];busy=false;actionBusy=false;finished=false;resultShown=false;resultSeenForWaiting=false;lastKey='';
}

function showJoin(){
 hide('game');hide('result');hide('lost');show('join');
 finished=false;resultShown=false;resultSeenForWaiting=false;buildCharacters();
 setStatus('');setJoinStatus('');
}

function showLost(message){
 hide('result');show('lost');
 el('lostText').textContent=message||'Saliste de la partida. Tu puesto y lo que pintaste siguen guardados.';
}

function rejoin(){
 if(!token){showJoin();setJoinStatus('Escribe tu nombre para volver a bordo.');return;}
 el('lostText').textContent='Buscando tu puesto...';
 post('/rejoin',{token:token}).then(function(r){
  if(r&&r.ok){saveIdentity(r);hide('lost');hide('join');show('game');el('joinBtn').disabled=false;setJoinStatus('');pollNow();}
  else {showLost((r&&r.error)||'No encontramos tu puesto. Puedes crear uno nuevo.');}
 });
}

// La casa del tesoro: el móvil ve la partida completa, no solo su lienzo.
function applyGame(g){
 if(!g)return;
 el('mapName').textContent=g.map||'ROBA COLORES';
 el('modeName').textContent=g.mode||'SIMULTÁNEO';
 el('phaseName').textContent=(g.phase||'sala').toUpperCase();
 if(g.pids&&g.pnames){
  for(var n=0;n<g.pids.length;n++)nameMap[g.pids[n]]=g.pnames[n];
 }
 if(g.pchars){
  taken=[];
  for(var k=0;k<g.pchars.length;k++)if(g.pids[k]!==id)taken.push(g.pchars[k]);
 }
 var strip=el('turnStrip'); strip.textContent='';
 var order=g.order||[];
 for(var i=0;i<order.length;i++){
  var pid=order[i];
  var t=document.createElement('span');
  t.className='turn'+(pid===g.current?' now':'')+(g.ponline&&g.ponline[pid]===false?' off':'');
  var pip=document.createElement('span'); pip.className='pip';
  pip.style.background=CHAR_COLORS[g.pchars&&g.pchars[pid]!=null?g.pchars[pid]:0];
  var nm=document.createElement('span'); nm.textContent=(g.pnames&&g.pnames[pid])||('J'+(pid+1));
  t.appendChild(pip); t.appendChild(nm); strip.appendChild(t);
 }
 var dice='—';
 if(g.diceKind===0)dice='avanza '+g.diceSteps;
 else if(g.diceKind===1)dice='pierde turno';
 else if(g.diceKind===2)dice='penalización de tiempo';
 el('diceText').textContent=dice;
 var face=g.diceKind===0?Math.max(0,Math.min(3,(g.diceSteps||1)-1)):g.diceKind===1?4:g.diceKind===2?5:0;
 el('diceCube').style.transform=DICE_ROT[face];
 el('posText').textContent=(g.ptiles&&id>=0&&g.ptiles[id]!=null)?('Casilla '+(g.ptiles[id]+1)):'—';
 var log=el('logLines'); log.textContent='';
 if(g.log)for(var j=0;j<g.log.length;j++){
  var d=document.createElement('div'); d.textContent='› '+g.log[j]; log.appendChild(d);
 }
 var phase=g.phase||'', mine=(g.current===id);
 var canRoll=mine&&phase.indexOf('tira el dado')>=0;
 var canChoose=mine&&phase.indexOf('elige camino')>=0;
 if(canRoll){
  show('turnActions');show('rollBtn');hide('pathChoices');
  el('rollBtn').disabled=actionBusy;
 }else if(canChoose){
  show('turnActions');hide('rollBtn');show('pathChoices');
  var choices=el('pathChoices');choices.textContent='';
  var opts=g.options||[];
  for(var q=0;q<opts.length;q++){
   var cb=document.createElement('button');cb.type='button';
   cb.textContent='CAMINO '+(q+1)+' · CAS. '+(opts[q]+1);
   cb.disabled=actionBusy;
   cb.onclick=function(k){return function(){choosePath(k);};}(opts[q]);
   choices.appendChild(cb);
  }
  if(opts.length===0)hide('pathChoices');
 }else hide('turnActions');
}

function drawFigure(fig,colors){
 var grid=el('figGrid');
 if(!fig||!fig.cells||!fig.w){hide('figWrap');return;}
 show('figWrap'); grid.textContent='';
 var fc=Math.max(3,Math.min(7,Math.floor(126/fig.w)));
 grid.style.setProperty('--fc',fc+'px');
 grid.style.gridTemplateColumns='repeat('+fig.w+','+fc+'px)';
 for(var i=0;i<fig.cells.length;i++){
  var c=document.createElement('span'); c.className='figCell';
  var v=fig.cells[i];
  if(v>=0){c.className='figCell ink';c.style.background=(colors&&colors[v])||DEFAULT_COLORS[v]||'#888';}
  grid.appendChild(c);
 }
}

function rollDie(){
 if(actionBusy||finished||id<0)return;
 actionBusy=true;el('rollBtn').disabled=true;
 post('/roll',{id:id}).then(function(r){
  actionBusy=false;
  if(r&&r.ok){
   el('diceCube').classList.add('rolling');
   setTimeout(function(){el('diceCube').classList.remove('rolling');},600);
   setStatus('Dado tirado.');pollNow();
  }
  else if(r&&r.error)setStatus(r.error);
 });
}
function choosePath(tile){
 if(actionBusy||finished||id<0)return;
 actionBusy=true;
 post('/choose',{id:id,tile:tile}).then(function(r){
  actionBusy=false;
  if(r&&r.ok){setStatus('Camino elegido.');pollNow();}
  else if(r&&r.error)setStatus(r.error);
 });
}

function applyState(s){
 if(!s)return;
 if(s.token){token=s.token;localStorage.setItem(TOKEN_KEY,token);}
 applyGame(s.game);
 if(s.abandoned||(s.game&&s.game.abandoned)){showResult(-1,true);return;}
 if(s.phase==='waiting'){
  hide('boardWrap'); show('waiting'); hide('figWrap');
  el('timer').textContent='--:--'; el('timer').classList.remove('danger');
  el('badge').textContent='TRIPULANTES '+(s.joined||0);
  var g=s.game||{};
  el('waitText').textContent=(g.current===id&&(g.phase||'').indexOf('tira el dado')>=0)
   ? 'ES TU TURNO · TIRA EL DADO ARRIBA.'
   : (g.current===id&&(g.phase||'').indexOf('elige camino')>=0)
   ? 'ES TU TURNO · ELIGE CAMINO ARRIBA.'
   : (s.message||'Mira la pantalla grande: alli esta la figura que hay que copiar.');
  if(s.guests&&s.names){
   nameMap={};taken=[];
   for(var i=0;i<s.guests.length;i++){
    nameMap[s.guests[i]]=s.names[i];
    if(s.characters&&s.characters[i]>=0)taken.push(s.characters[i]);
   }
   var list=el('crewList'); list.textContent='';
   for(var j=0;j<s.guests.length;j++){
    var sp=document.createElement('span');
    sp.className='sailor'+(s.guests[j]===id?' you':'')+(s.online&&s.online[j]===false?' off':'');
    sp.textContent=(j+1)+'. '+s.names[j]; list.appendChild(sp);
   }
   buildCharacters();
  }
  el('leaveBtn').style.display='';
  if(id>=0&&s.guests&&s.guests.indexOf(id)<0){
   if(token)showLost('Tu puesto ya no responde. Usa VOLVER A UNIRME o crea uno nuevo.');
   else {clearIdentity();showJoin();setJoinStatus('Tu puesto ya no existe. Vuelve a unirte.');}
   return;
  }
  if(s.finished&&!resultSeenForWaiting)showResult(s.winnerId);
  return;
 }
 resultSeenForWaiting=false;
 show('game'); hide('waiting'); hide('lost'); show('boardWrap');
 el('leaveBtn').style.display='none';
 if(s.width&&s.height)buildBoard(s.width,s.height);
 drawFigure(s.figure,s.colors);
 var board=el('board'), cells=board.children;
 if(s.grid){
  for(var k=0;k<cells.length&&k<s.grid.length;k++){
   var v=s.grid[k], c=cells[k];
   if(v>=0){c.className='cell paint';c.style.background=s.colors&&s.colors[v]?s.colors[v]:DEFAULT_COLORS[v];}
   else {c.className='cell empty';c.style.background='';}
  }
 }
 buildPalette(s.colors,s.colorNames,s.counts);
 el('timer').textContent=fmt(s.remaining||0);
 el('timer').classList.toggle('danger',(s.remaining||0)<=10);
 el('badge').textContent=CATEGORIES[s.category]||'RETO';
 if(s.locked){show('lock');setStatus('Estas bloqueado unos segundos.');}else hide('lock');
 finished=!!s.finished;
 if(finished)showResult(s.winnerId);
}

function poll(){
 if(id<0){pollTimer=setTimeout(poll,500);return;}
 fetch('/state?id='+encodeURIComponent(id),{cache:'no-store'})
  .then(function(r){return r.json();})
  .then(function(s){
   pollDelay=250;
   if(s&&!s.ok&&s.error&&token){showLost(s.error);return;}
   applyState(s);
  })
  .catch(function(){pollDelay=Math.min(1000,pollDelay*2);setStatus('Sin conexion, reintentando...');});
 pollTimer=setTimeout(poll,pollDelay);
}
function pollNow(){if(pollTimer)clearTimeout(pollTimer);pollTimer=setTimeout(poll,120);}

function enterGame(){hide('join');hide('lost');hide('result');show('game');finished=false;resultShown=false;pollNow();}
function leaveGame(){
 var oldId=id;
 if(oldId>=0)post('/leave',{id:oldId});
 clearIdentity();showJoin();
}

el('joinForm').addEventListener('submit',function(e){
 e.preventDefault();
 var name=el('name').value.trim();
 if(!name){setJoinStatus('Escribe tu nombre de pirata.');return;}
 if(selected<0){setJoinStatus('Elige un personaje.');return;}
 if(joinBusy)return;
 joinBusy=true; el('joinBtn').disabled=true; setJoinStatus('Subiendo a bordo...');
 post('/join',{name:name,character:selected,token:token}).then(function(r){
  joinBusy=false; el('joinBtn').disabled=false;
  if(!r||!r.ok){setJoinStatus(r&&r.error?r.error:'No se pudo unir.');return;}
  savedName=name;savedChar=selected;saveIdentity(r);
  setJoinStatus(''); enterGame();
 });
});
el('eraseBtn').onclick=function(){eraseMode=!eraseMode;el('eraseBtn').classList.toggle('on',eraseMode);el('paletteHint').textContent=eraseMode?'BORRANDO':'ELIGE UN COLOR';setStatus(eraseMode?'Modo borrar activo.':'Modo pintar activo.');};
el('finishBtn').onclick=function(){
 if(finished||id<0)return;
 post('/finish',{id:id}).then(function(r){
  if(r&&r.ok){showResult(r.winnerId);pollNow();}
  else if(r&&r.error)setStatus(r.error);
 });
};
el('rollBtn').onclick=rollDie;
el('leaveBtn').onclick=leaveGame;
el('againBtn').onclick=leaveGame;
el('resumeBtn').onclick=rejoin;
el('lostHomeBtn').onclick=function(){clearIdentity();showJoin();};
el('reconnectBtn').onclick=function(){rejoin();};
el('abandonBtn').onclick=function(){
 if(id<0||finished)return;
 if(!window.confirm('¿Cerrar la partida para todos? No habrá ganador.'))return;
 post('/abandon',{id:id}).then(function(r){
  if(r&&r.ok){showResult(-1,true);pollNow();}
  else if(r&&r.error)setStatus(r.error);
 });
};

buildCharacters(); buildPalette(null,null,null);
savedName=localStorage.getItem(NAME_KEY)||'';
savedChar=parseInt(localStorage.getItem(CHAR_KEY),10);
token=localStorage.getItem(TOKEN_KEY)||'';
if(token)rejoin();
else {var savedId=parseInt(localStorage.getItem(STORE_KEY),10);if(savedId>=0&&savedId<4)clearIdentity();showJoin();}
poll();
</script>
</body>
</html>
";
    }
}
