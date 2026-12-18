// node tests/WebChecks.js — exercise the embedded phone page offline, without a cabinet.
'use strict';
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm'),assert=require('node:assert/strict');
const html=fs.readFileSync(path.join(__dirname,'../web/index.html'),'utf8');
const script=html.match(/<script>([\s\S]+?)<\/script>/)[1];
const markup=html.split('<script>')[0];
const allIds=[...markup.matchAll(/\bid="([^"]+)"/g)].map(m=>m[1]);
assert.equal(new Set(allIds).size,allIds.length,'Duplicate HTML ID');
function checkScrollStyles(source){
 assert.match(source,/@font-face\s*\{[^}]*MainithmUI[^}]*ui-round\.woff2[^}]*font-weight:\s*100 500[^}]*font-display:\s*swap/);
 assert.match(source,/@font-face\s*\{[^}]*MainithmUI[^}]*ui-round-bold\.woff2[^}]*font-weight:\s*501 900[^}]*font-display:\s*swap/);
 assert.match(source,/font-variant-numeric:\s*lining-nums tabular-nums/);
 assert.doesNotMatch(source,/。(?=['"<])|手输|手动打开/);
 assert.ok(source.includes("font-src 'self'"));
 assert.ok(source.includes('ui-rounded'));
 assert.ok(source.includes('--numbers:MainithmUI'));
 // Scroll thumbs use a single neutral shade on both sides of a theme reveal.
 const lightness=hex=>{
   if(hex.length===3)hex=[...hex].map(x=>x+x).join('');
   const linear=hex.match(/../g).map(x=>parseInt(x,16)/255).map(v=>v<=.04045?v/12.92:((v+.055)/1.055)**2.4);
   return linear[0]*.2126+linear[1]*.7152+linear[2]*.0722
 };
 const thumb=lightness(source.match(/--thumb:#([a-f0-9]{6})/i)[1]);
 const backgrounds=[...source.matchAll(/--(?:bg|paper|soft|wash):#([a-f0-9]{6}|[a-f0-9]{3})\b/ig)];
 assert.ok(backgrounds.length>=8);
 for(const [,hex] of backgrounds){
   const bg=lightness(hex),contrast=(Math.max(bg,thumb)+.05)/(Math.min(bg,thumb)+.05);
   assert.ok(contrast>=3,'Scrollbar contrast below 3:1 against #'+hex)
 }
 assert.match(source,/scrollbar-gutter:\s*stable/);
 assert.match(source,/prefers-reduced-motion:\s*reduce[^}]+dialog::backdrop[^}]+transition:none/)
}
checkScrollStyles(html);
const elements=new Map(),cache=new Map(),calls=[],intervals=[],events={};
function dom(id){
 if(!elements.has(id)){
   const el={
     value:'',hidden:false,textContent:'',style:{},dataset:{},innerHTML:'',children:[],
     classList:{add(){},remove(){},toggle(){}},setAttribute(k,v){this[k]=String(v)},
     removeAttribute(k){delete this[k]},appendChild(child){this.children.push(child)},
     showModal(){this.open=true},close(){this.open=false;this.onclose?.()},
     querySelectorAll(){return []},querySelector(){return null},
     getBoundingClientRect(){return {top:600}},
     scrollIntoView(){this.scrolled=true},focus(){},blur(){}
   };
   elements.set(id,el);
 }
 return elements.get(id)
}
const storage={getItem:k=>cache.get(k)??null,setItem:(k,v)=>cache.set(k,v)};
const station={game:'mai',scanned:true,online:true,busy:false,page:1,track:1,limit:3,currentLimit:3,revision:12,queue:[],mine:null};
const song=(id,groupId,type,title,constants,match='ok',more={})=>
 ({id,groupId,type,title,artist:'test',genre:'other',version:'1',match,constants,cost:1,...more});
const data={
 revision:12,game:'mai',otherScanned:true,
 songs:[
   song(70,70,'STD','ジングルベル','6/8.6/10.9/14.4/14.2','ok',{aliases:'圣诞'}),
   song(10070,70,'DX','ジングルベル','5/7.8/10.8/14.6/-'),
   song(100070,70,'UTAGE','[即]ジングルベル','14.6','none',{special:true,specialLabel:'即 14.6'}),
   song(713,713,'STD','Another','4/9/11/14.5/-','none',{cost:2}),
   song(825,825,'STD','雷切-RAIKIRI-','5/7/9/13.7/-','review'),
   song(11111,11111,'DX','sølips','6/10/11/15/-','cut'),
   song(888,888,'STD','<z>','-/-/-/-/-','none'),
   song(110000,1,'UTAGE','OnlySpecial','13.6','none',{special:true,specialLabel:'光 13.6'})
 ],
 other:[
   song(70,70,'CHU','Different song, same ID','5/9/12/14/15','trial'),
   song(144,144,'CHU','Aragami','3/6/9/14.6/-'),
   ...[5,3,7].map((x,i)=>song(8100+i,144,'WE','Aragami','-','none',{special:true,specialLabel:'☆'+x}))
 ]
};
const ctx=vm.createContext({
 window:{innerWidth:390,innerHeight:850,localStorage:storage,sessionStorage:storage,scrollTo(){},addEventListener(){}},
 document:{getElementById:dom,documentElement:dom('root'),querySelectorAll(){return []},addEventListener(type,fn){events[type]=fn}},
 matchMedia:()=>({matches:false}),location:{hash:''},crypto:require('node:crypto').webcrypto,
 innerHeight:850,AbortController,URLSearchParams,queueMicrotask,
 setTimeout(){},clearTimeout(){},clearInterval(){},setInterval(fn,ms){intervals.push(ms)},
 fetch:async(url,opts)=>{
   calls.push([url,opts.body]);
   return {ok:true,json:async()=>url==='/api/state'?{...station}:url==='/api/songs'?data:{ok:true}};
 }
});
function run(source){return vm.runInContext(source,ctx,{timeout:2500})}
function contains(id,re){assert.match(dom(id).innerHTML,re)}
function ids(){return run("visible.map(x=>x.id).join(',')")}
function checkSearch(){
 ctx.aliasRows=[
   song(1,1,'STD','Other Emperor','-','none',{aliases:'帝王|白皇帝'}),
   song(2,2,'STD','the EmpErroR','-','ok',{artist:'A・B',aliases:'皇帝|T Em|跳棋|甲|乙|丙|丑|<name>|刘禹锡三年理白帝'}),
   song(3,3,'STD','ハ・ロ','-','ok',{aliases:'Raven Emperor|鸦皇|渡鸦之皇'}),
   song(4,1729,'DX','-','-')
 ];
 run("const aliasLib=makeLibrary('mai',aliasRows)");
 const ids=(query,queue=false)=>{
   ctx.testQuery=query;
   return run("findSongs(aliasLib,prefs.mai,{...view(),query:testQuery},"+queue+").map(g=>g.id).join(',')")
 };
 assert.equal(ids('皇帝'),'2,1');
 for(const q of ['tHe EMpERroR','ＴＨＥＥＭＰ',' the　-  ErroR ','ab 跳棋','理白','t_eM','跳 棋'])assert.equal(ids(q),'2',q);
 for(const q of ['はろ','ﾊ･ﾛ','RAvenEmP','渡鸦','鸦皇'])assert.equal(ids(q,true),'3',q);
 assert.equal(ids('－'),'1729');
 assert.equal(ids('1729'),'1729');assert.equal(ids('4'),'1729');
 assert.equal(ids('・'),'');
 assert.equal(ids('   '),'1,2,3,1729');
 assert.equal(run('aliasLib.byId.get(3).title'),'ハ・ロ');
 run("view().query='理白';renderAliases(aliasLib.byId.get(2));view().query=''");
 contains('aliases',/刘禹锡三年理白帝.*<details/);contains('aliases',/&lt;name&gt;/);
 run("setAliases(aliasLib.byId.get(2),['On My Phone'])");
 assert.equal(ids('onmyph'),'2');
 run("setAliases(aliasLib.byId.get(2),[])");
 assert.equal(ids('onmyph'),'');
}
async function checkLargeLibrary(){
 const count=6000;
 ctx.largeRows=Array.from({length:count},(_,i)=>song(i+1,i+1,'DX','Track '+i,'5/8/11.5/14.6/-','ok',
   {aliases:'曲目 '+i+'|Artist '+i+'|Other '+i+'|中文別名'+i}));
 const stub=ctx.setTimeout;
 ctx.setTimeout=setTimeout;
 const start=performance.now();
 try{ctx.big=await run("prepareLibrary('mai',largeRows,requestEpoch)")}
 finally{ctx.setTimeout=stub}
 const index=Math.round(performance.now()-start);
 assert.equal(ctx.big.tracks.length,count);
 const before=performance.now();
 const totals=run("['','ＴＲＡＣＫ５９９９','artist 5999','別名5999','other','不存在'].map(query=>findSongs(big,prefs.mai,{...newView(),query},false).length)");
 assert.deepEqual([...totals],[count,1,2,1,count,0]);
 assert.equal(run("findSongs(big,prefs.mai,{...newView(),query:'artist 5999'},false)[0].id"),6000);
 const time=Math.round(performance.now()-before);
 console.log('PASS '+count+' tracks, chunked indexing '+index+' ms, seven search and sort passes '+time+' ms');
 delete ctx.big;delete ctx.largeRows;
}
async function main(){
 run(script);
 assert.equal(dom('login').hidden,false);
 assert.match(markup,/玩家授权码/);
 assert.doesNotMatch(html,/:root\.changing body \*/);
 run("$('theme').onclick()");assert.equal(dom('root').dataset.theme,'dark');
 run("$('theme').onclick()");assert.equal(dom('root').dataset.theme,'light');
 run("token='test'");
 station.status='已发送。请在机台确认。';
 await run('refresh()');
 assert.equal(dom('feedbackText').textContent,'已发送。请在机台确认');
 delete station.status;
 assert.equal(ids(),'1,70,713,825,888,11111');
 assert.ok(intervals.includes(3500));
 const shifts=[];
 ctx.window.scrollBy=(_,delta)=>shifts.push(delta);
 ctx.window.scrollY=340;
 ctx.anchorRow={dataset:{group:'70'},isConnected:true,getBoundingClientRect:()=>({top:118,bottom:221})};
 run('onScreen.add(anchorRow)');
 const change=dom('songs').querySelector;
 dom('songs').querySelector=()=>({getBoundingClientRect:()=>({top:232})});
 run("const oldAnchor=scrollAnchor();anchorRow.isConnected=false;restoreAnchor(oldAnchor);onScreen.clear()");
 assert.deepEqual(shifts,[114]);
 dom('songs').querySelector=change;ctx.window.scrollY=0;
 const oldListing=dom('songs').innerHTML;
 await run("refresh()");
 assert.equal(dom('songs').innerHTML,oldListing);
 assert.equal(calls.filter(x=>x[0]==='/api/songs').length,1);
 checkSearch();
 await checkLargeLibrary();
 assert.equal(run("visibleGroups.get(70).pages.map(p=>p[0].type).join(',')"),'STD,DX,UTAGE');
 run("$('query').value='圣诞';$('query').oninput()");
 assert.equal(run("visibleGroups.get(70).pages.length"),3);
 contains('songs',/别名 圣诞/);
 run("view().filter={type:'DX',tier:3};renderSongs();$('shuffle').onclick()");
 assert.equal(run('currentId'),10070);contains('activeFilters',/清空筛选/);
 run("$('reroll').onclick()");assert.equal(calls.filter(x=>x[0]==='/api/jump').length,0);
 run("$('sheet').close()");
 events.click({target:{closest:()=>({dataset:{clearFilters:'1'}})}});
 assert.equal(run("view().query"),'圣诞');assert.equal(run("visibleGroups.get(70).pages.length"),3);
 const nodes={'.open':dom('openRow'),'.add[data-open]':dom('rowPick'),'.side':dom('rowSide'),'.byline':dom('rowLine'),'.chips':dom('rowGrades')};
 dom('songs').children=[{
   dataset:{group:70},matches:()=>false,getBoundingClientRect:()=>({top:0,bottom:100}),querySelector:selector=>nodes[selector]
 }];
 run("cycleRows()");
 assert.equal(nodes['.open'].dataset.open,10070);assert.equal(nodes['.add[data-open]'].dataset.open,10070);contains('rowGrades',/14\.6/);
 run("cycleRows()");
 assert.equal(nodes['.open'].dataset.open,100070);contains('rowGrades',/即 14\.6/);
 run("cycleRows()");
 assert.equal(nodes['.open'].dataset.open,70);
 dom('songs').children=[];
 run("$('clearQuery').onclick()");
 contains('songs',/&lt;z&gt;/);contains('songs',/可拼机/);contains('songs',/不可拼机/);contains('songs',/待复核/);
 assert.doesNotMatch(dom('songs').innerHTML,/data-pick/);
 run("view().sort='level';view().asc=false;renderSongs()");
 assert.equal(ids(),'11111,70,713,825,1,888');
 run("$('order').onclick()");
 assert.equal(ids(),'825,70,713,11111,1,888');
 run("view().filter={type:'DX',min:14.5,max:14.7,tier:3};view().query='圣诞';renderSongs()");
 assert.equal(ids(),'70');assert.equal(run('visible[0].first.id'),10070);
 run("view().filter={};view().query='ＳＯＬＩＰＳ';renderSongs()");
 assert.equal(ids(),'11111');
 run("view().query='100070';renderSongs();showSong(100070)");
 contains('sheetBody',/即 14\.6/);contains('sheetFoot',/找到歌曲/);
 run("$('sheet').onclose()");assert.equal(run('currentId'),100070,'ignore a previous dialog close after reopening');
 assert.equal(dom('jump').disabled,false);
 assert.equal(run("pollDelay()"),950);
 run("s.busy=s.pendingMine=true;s.page=3;updateDetails()");
 assert.equal(dom('jump').disabled,true);assert.match(dom('reason').textContent,/机台确认/);
 assert.equal(run("pollDelay()"),650);
 run("s.pendingMine=false;updateDetails()");
 assert.match(dom('reason').textContent,/其他选曲/);
 run("s.busy=false;s.page=1;s.canJump=false;updateDetails();$('jump').onclick()");
 assert.equal(dom('jump').disabled,true);assert.equal(calls.filter(x=>x[0]==='/api/jump').length,0);
 run("s.canJump=true;updateDetails()");
 await run("Promise.all([$('jump').onclick(),$('jump').onclick()])");
 await new Promise(setImmediate);
 assert.deepEqual(calls.filter(x=>x[0]==='/api/jump'),[['/api/jump','id=100070&game=mai']]);
 run("$('sheet').close();switchPage('library','chu')");
 for(const [width,pages] of [[320,2],[360,2],[390,2],[720,1],[1280,1]]){
   ctx.window.innerWidth=width;run("renderSongs()");
   assert.equal(run("visibleGroups.get(144).pages.length"),pages);
   assert.equal(run("visibleGroups.get(144).pages.flat().length"),4);
 }
 run("showSong(8100)");
 contains('sheetBody',/☆5/);contains('sheetBody',/☆3/);contains('sheetBody',/☆7/);
 assert.equal(dom('jump').disabled,true);
 run("$('jump').onclick()");
 assert.equal(calls.filter(x=>x[0]==='/api/jump').length,1);
 run("$('sheet').close();switchPage('queue')");
 assert.equal(run("view().query"),'');assert.equal(run("view().sort"),'match');
 assert.equal(ids(),'70,825,713,888,11111');
 assert.doesNotMatch(dom('songs').innerHTML,/UTAGE|OnlySpecial|Aragami/);
 run("$('pickMore').onclick()");
 run("$('shuffle').onclick()");assert.equal(run("stationTrack(currentId).special"),false);
 run("$('sheet').close()");
 assert.equal(run('tab'),'queue');assert.equal(dom('library').scrolled,true);
 assert.equal(dom('basket').hidden,true);
 ctx.window.innerWidth=320;run("checkBasket()");
 assert.equal(dom('basket').hidden,false);
 events.click({target:{closest:()=>({dataset:{tab:'queue'}})}});
 assert.equal(dom('queue').scrolled,true);
 const frames=[],positions=[];
 ctx.document.querySelector=()=>({getBoundingClientRect:()=>({bottom:60})});
 ctx.document.documentElement.scrollHeight=5400;
 ctx.performance={now:()=>0};
 ctx.window.requestAnimationFrame=fn=>frames.push(fn);
 ctx.window.cancelAnimationFrame=()=>{frames.length=0};
 ctx.window.scrollTo=(_,pos)=>positions.push(pos);
 run("scrollToPanel($('library'))");
 frames.shift()(80);frames.shift()(235);
 assert.ok(positions[0]>0&&positions[0]<526);assert.equal(positions[1],526);
 run("scrollToPanel($('queue'));stopPanelScroll()");
 assert.equal(frames.length,0);
 delete ctx.window.requestAnimationFrame;
 ctx.window.scrollTo=()=>{};
 ctx.window.innerWidth=1280;run("checkBasket()");
 assert.equal(dom('basket').hidden,true);
 run("showSong(10070)");contains('sheetFoot',/togglePick/);assert.doesNotMatch(dom('sheetFoot').innerHTML,/id="jump"/);
 run("$('togglePick').onclick()");
 assert.equal(run("togglePick(100070)"),false);
 const timerCount=intervals.length;
 const add=dom('pick713');let picked=false,pulses=0;
 add.dataset.pick='713';add.closest=()=>({dataset:{group:'713'}});
 add.classList={contains:()=>picked,toggle:(_,v)=>picked=v};
 add.querySelector=()=>({animate(){pulses++}});
 dom('songs').querySelectorAll=q=>q==='.add'?[add]:[];
 assert.equal(run("togglePick(713)"),true);assert.equal(run('weight()'),3);
 assert.equal(add.title,'移出曲单');assert.equal(picked,true);
 run("renderQueue()");assert.equal(pulses,1,'automatic refresh should not flash the action again');
 run('reducedMotion.matches=true;togglePick(713)');assert.equal(add.title,'加入曲单');
 run('togglePick(713);reducedMotion.matches=false');assert.equal(pulses,1);
 assert.equal(intervals.length,timerCount,'do not rebuild all results when updating a queue button');
 dom('songs').querySelectorAll=()=>[];
 assert.equal(run("togglePick(825)"),false);
 run("$('nick').value='台一';$('player').value='ABC';view().query='排队';switchPage('library')");
 assert.equal(run("browsing()"),'chu');
 assert.equal(run("weight()"),3);
 run("switchPage('library','mai')");
 assert.equal(run("view().query"),'100070');
 run("switchPage('queue')");
 assert.equal(run("view().query"),'排队');assert.equal(run('checkQueue()'),'');
 run("s.allowQueue=false;renderQueue()");
 assert.match(run("checkQueue()"),/暂停/);
 assert.equal(run("togglePick(713)"),false);
 run("s.allowQueue=true;$('nick').value='   ';checkForm()");
 assert.equal(run("checkQueue()"),'');
 assert.match(dom('formMessage').textContent,/ABC/);
 run("$('save').onclick()");
 contains('sheetBody',/10070.*Another/);
 assert.equal(calls.filter(x=>x[0]==='/api/queue').length,0);
 run("s.limit=4;$('confirmDraft').onclick();s.limit=3");
 assert.equal(calls.filter(x=>x[0]==='/api/queue').length,0);
 await run("$('save').onclick();Promise.all([$('confirmDraft').onclick(),$('confirmDraft').onclick()])");
 await new Promise(setImmediate);
 assert.equal(calls.filter(x=>x[0]==='/api/queue').length,1);
 run("chosen=[];renderQueue();$('reuse').onclick()");
 assert.equal(run("chosen.join(',')"),'10070,713');
 assert.equal(calls.filter(x=>x[0]==='/api/queue').length,1);
 assert.equal(new URLSearchParams(calls.find(x=>x[0]==='/api/queue')[1]).get('nick'),'ABC');
 assert.equal(new URLSearchParams(calls.find(x=>x[0]==='/api/queue')[1]).get('ids'),'10070,713');
 assert.equal(run("prefs.mai.orders.join(',')"),'10070,713');
 assert.equal(run("prefs.mai.recent.join(',')"),'100070');
 assert.equal(run("prefs.chu.recent.length"),0);
 run("view().scope='recent';view().query='';renderSongs()");
 assert.equal(ids(),'70,713');
 assert.equal(run("visible[0].first.id"),10070);
 await new Promise(setImmediate);
 run("switchPage('library','mai');showSong(713)");
 for(const blocked of ["s.linked=true","s.page=2","s.busy=true","s.track=3","s.queue=[{active:true}]","s.allowJump=false"]){
   run("s.linked=false;s.page=1;s.busy=false;s.track=1;s.queue=[];"+blocked+";updateDetails();$('jump').onclick()");
   assert.equal(dom('jump').disabled,true,blocked);
 }
 assert.equal(calls.filter(x=>x[0]==='/api/jump').length,1);
 run("$('sheet').close();switchPage('queue')");
 run("view().limit=96");
 station.scanned=false;station.revision=data.revision=13;data.otherScanned=false;
 await run("refresh()");
 assert.equal(ids(),'');assert.equal(run("canUse()"),false);
 assert.equal(run("view().limit"),96,'background revision preserves loaded page size');
 run("switchPage('library','chu')");
 contains('songs',/配对另一台机/);assert.equal(ids(),'');
 run("switchPage('library','mai')");
 contains('songs',/更新本机曲库/);assert.equal(ids(),'');
 assert.equal(calls.filter(x=>x[0].startsWith('/api/jacket')).length,0);
 // Artwork must use the same credential headers as song requests, with bounded lifetime.
 const requests=[],rendered=[],released=[],fades=[];
 ctx.fetch=async(url,options)=>{
    requests.push([url,options.headers]);
    return {ok:true,blob:async()=>({type:'image/jpeg'})};
 };
 ctx.URL={createObjectURL(){return 'blob:test'},revokeObjectURL(src){released.push(src)}};
 ctx.document.createElement=()=>({});
 ctx.tile={isConnected:true,dataset:{cover:'mai/70'},appendChild:img=>{rendered.push(img.src);fades.push(!!img.className)}};
 run("enqueueCover(tile);enqueueCover(tile)");
 await new Promise(setImmediate);
 run("enqueueCover(tile);resetCovers()");
 assert.equal(requests.length,1);
 assert.equal(requests[0][0],'/api/jacket/mai/70');
 assert.equal(requests[0][1]['X-Mainithm'],'test');
 assert.match(requests[0][1]['X-Device'],/^[a-f0-9]{32}$/);
 assert.deepEqual(rendered,['blob:test','blob:test','blob:test']);assert.deepEqual(released,['blob:test']);
 assert.deepEqual(fades,[true,true,false],'cached covers must not flash on rerender');
 ctx.fetch=async()=>({ok:false,status:401,json:async()=>({error:'请输入机台的 6 位授权码。'})});
 await run('refresh()');assert.equal(dom('login').hidden,false);
 assert.equal(dom('authError').textContent,'请输入机台的 6 位授权码');
 console.log('PASS dual-weight fonts, prompt punctuation, scroll timing, prompt ownership, alias and symbol search, filtered shuffle, review, repeat orders, duplicate taps, mobile setlist, split search and reservations, 5 viewports, chart rotation, filters, sort, specials, capacity, histories, empty libraries, jackets, optional nickname and access control');
}
// Admin and player sessions must never share credentials.
async function adminChecks(){
 const source=fs.readFileSync(path.join(__dirname,'../web/admin.html'),'utf8');
 checkScrollStyles(source);
 const ids=[...source.split('<script>')[0].matchAll(/\bid="([^"]+)"/g)].map(m=>m[1]);
 assert.equal(new Set(ids).size,ids.length);
 assert.doesNotMatch(source,/:root\.changing body \*/);
 const state={
   game:'mai',online:true,page:1,track:1,limit:4,linked:false,busy:false,requireCode:true,allowJump:true,allowQueue:true,
   accessRevision:17,queueRevision:'queue-A',status:'机台已连接。',
   code:'000000',stations:[{game:'mai',online:true,url:'http://local.invalid/#player'},{game:'chu',online:true,url:'http://peer.invalid/#other'}],
   queue:[{ticket:5,nick:'<nickname>。',count:3,active:true},{ticket:6,nick:'guest',count:4,active:false}]
 };
 const requests=[],revoked=[];
 let status=200,files=0,created=0;
 class LocalUrl extends URL{
   static createObjectURL(){return 'blob:'+ ++files}
   static revokeObjectURL(url){revoked.push(url)}
 }
 const admin=vm.createContext({
   window:ctx.window,document:{
     documentElement:dom('root-admin'),querySelectorAll(){return []},addEventListener(){},getElementById:id=>dom('admin-'+id),
     createElement(){
       const key='created-'+ ++created,el=dom(key);
       el.querySelector=q=>dom(key+q);return el
     }
   },
   URL:LocalUrl,AbortController,URLSearchParams,matchMedia:ctx.matchMedia,setTimeout(){},clearTimeout(){},
   fetch:async(url,options)=>{
     const path=url.slice('/api/admin/'.length),params=new URLSearchParams(options.body);
     requests.push({path,headers:options.headers,params});
     if(status!==200)return {ok:false,status,json:async()=>({error:'请重新登录'})};
     const conflict={status:409,ok:false,json:async()=>({error:'版本已改变'})};
     if(path==='access'){
       if(params.get('revision')!==String(state.accessRevision))return conflict;
       for(const k of ['allowQueue','allowJump','requireCode'])state[k]=params.get(k)==='1';
       state.accessRevision++
     }
     if(path==='action'&&!['rotateQr','rotateCode'].includes(params.get('name'))){
       if(params.get('revision')!==state.queueRevision)return conflict;
       state.queueRevision+='.'
     }
     if(path==='action'&&params.get('name')==='rotateQr')state.stations[0].url='http://local.invalid/#new';
     const output=path==='login'?{token:'test-admin'}:path==='state'?structuredClone(state):{ok:true};
     return {ok:true,json:async()=>output,blob:async()=>({type:'image/png',size:20})}
   }
 });
 const go=code=>vm.runInContext(code,admin,{timeout:2000});
 const el=id=>dom('admin-'+id);
 const sent=key=>requests.filter(x=>x.path===key);
 const codeText=()=>el('codeFirst').textContent+el('codeLast').textContent;
 assert.match(source,/<span id="codeFirst"><\/span><span id="codeLast"><\/span>/);
 const settle=()=>new Promise(setImmediate);
 const login=async()=>{el('password').value='test password';await go("$('login').onsubmit({preventDefault(){}})");await settle()};
 go(source.match(/<script>([\s\S]+?)<\/script>/)[1]);assert.equal(requests.length,0);
 await login();
 assert.equal(el('auth').hidden,true);
 assert.equal(el('accessHint').hidden,true);
 assert.equal(el('password').value,'');
 assert.equal(sent('login')[0].params.get('password'),'test password');
 assert.equal(sent('login')[0].headers['X-Admin'],undefined);
 assert.equal(el('manage-chu').href,'http://peer.invalid/admin');
 assert.equal(el('manage-mai').hidden,true);
 assert.equal(codeText(),'••••••');
 go("$('revealCode').onclick()");assert.equal(codeText(),'000000');
 assert.equal(el('codeFirst').textContent,'000');assert.equal(el('codeLast').textContent,'000');
 state.requireCode=false;await go('refresh()');
 assert.equal(codeText(),'••••••');assert.equal(el('codeTools').hidden,false);
 assert.equal(el('codeHint').textContent,'扫码可直接连接');
 go("$('revealCode').onclick()");assert.equal(codeText(),'000000');
 state.requireCode=true;await go('refresh()');
 assert.equal(el('codeHint').textContent,'扫码验证已开启');
 assert.equal(codeText(),'••••••');
 assert.equal(dom('created-1strong').textContent,'<nickname>。');
 assert.match(el('status').textContent,/机台已连接$/);
 assert.equal(el('offer').disabled,false);
 state.busy=true;await go('refresh()');
 assert.equal(el('offer').disabled,true);
 assert.match(el('queueHint').textContent,/等待机台确认/);
 go("$('offer').onclick()");assert.equal(sent('action').length,0);
 assert.equal(files,2);assert.equal(sent('qr/mai').length,1);
 go("$('allowQueue').onclick()");await go('refresh()');
 assert.equal(el('save').disabled,false);
 assert.equal(el('accessHint').hidden,false);
 await go("$('save').onclick()");
 assert.equal(state.allowQueue,false);
 assert.equal(sent('access')[0].params.get('allowJump'),'1');
 assert.equal(sent('access')[0].params.get('revision'),'17');
 // The values could have changed and been restored by another administrator.
 go("$('allowJump').onclick()");state.accessRevision+=2;await go('refresh()');
 assert.equal(el('save').disabled,true);
 go("$('save').onclick()");assert.equal(sent('access').length,1);
 go("$('reset').onclick();$('allowJump').onclick()");
 // Another administrator writes between the last poll and submitting the form.
 state.allowQueue=true;state.accessRevision++;
 await go("$('save').onclick()");
 assert.equal(sent('access').length,2);
 assert.equal(sent('access')[1].params.get('revision'),'20');
 assert.equal(el('allowQueue')['aria-checked'],'true');assert.equal(el('allowJump')['aria-checked'],'true');
 assert.equal(el('save').disabled,true);assert.match(el('toast').textContent,/重试/);
 await go("$('allowJump').onclick();$('save').onclick()");
 assert.equal(sent('access')[2].params.get('revision'),'21');
 assert.equal(state.allowQueue,true);assert.equal(state.allowJump,false);
 go("$('rotateQr').onclick()");
 assert.equal(el('dialog').open,true);assert.equal(sent('action').length,0);
 go("$('back').onclick()");
 assert.equal(sent('action').length,0);
 await go("$('rotateQr').onclick();$('confirm').onclick()");
 await settle();
 assert.equal(sent('action')[0].params.get('name'),'rotateQr');
 assert.equal(sent('action')[0].params.has('revision'),false);
 assert.equal(sent('qr/mai').length,2);assert.equal(sent('qr/chu').length,1);
 assert.ok(revoked.includes('blob:1'));
 go("$('clear').onclick()");
 state.queue.push({ticket:7,nick:'new guest',count:1});
 await go('refresh()');go("$('confirm').onclick()");
 assert.equal(sent('action').length,1,'do not clear a changed queue');
 await go("command('remove',7);$('confirm').onclick()");
 assert.equal(sent('action')[1].params.get('ticket'),'7');
 assert.equal(sent('action')[1].params.get('revision'),'queue-A');
 // The ticket list can look identical after a queue revision change.
 go("$('skip').onclick()");state.queueRevision='queue-B';await go('refresh()');
 go("$('confirm').onclick()");assert.equal(sent('action').length,2);
 go("$('skip').onclick()");state.queueRevision='queue-C';await go("$('confirm').onclick()");
 assert.equal(sent('action').length,3);assert.equal(sent('action')[2].params.get('revision'),'queue-B');
 assert.match(el('toast').textContent,/队列.*重试/);assert.equal(go('state.queueRevision'),'queue-C');
 state.busy=false;await go('refresh()');
 await go("Promise.all([$('offer').onclick(),$('offer').onclick()])");
 assert.equal(sent('action').length,4);
 assert.equal(sent('action')[3].params.get('revision'),'queue-C');
 await go("$('clear').onclick();$('confirm').onclick()");
 assert.equal(sent('action')[4].params.get('revision'),'queue-C.');
 state.queue[0].active=false;await go('refresh()');
 await go("$('next').onclick()");
 assert.equal(sent('action')[5].params.get('revision'),'queue-C..');
 await go("$('rotateCode').onclick();$('confirm').onclick()");
 assert.equal(sent('action')[6].params.has('revision'),false);
 state.queue[0].active=false;state.queue[0].called=true;
 await go('refresh()');go("$('finish').onclick()");
 assert.match(el('message').textContent,/保留排队位置/);
 await go("$('confirm').onclick()");
 assert.equal(sent('action')[7].params.get('revision'),'queue-C...');
 go("$('finish').onclick()");
 status=401;await go('refresh()');
 assert.equal(go('token'),'');
 assert.equal(el('auth').hidden,false);
 assert.equal(el('dashboard').hidden,true);
 assert.equal(el('dialog').open,false);
 assert.equal(el('img-mai').src,undefined);assert.equal(codeText(),'');
 go("$('revealCode').onclick()");
 assert.doesNotMatch(codeText(),/000000/);
 assert.equal(go('links.size'),0);assert.equal(revoked.length,3);
 status=200;await login();await go("$('logout').onclick()");
 assert.equal(sent('logout').length,1);
 assert.equal(go('token'),'');
 assert.equal(requests.filter(x=>x.path!=='login').every(x=>x.headers['X-Admin']==='test-admin'&&!x.headers['X-Mainithm']),true);
 assert.equal([...cache.values()].some(v=>v.includes('test-admin')||v.includes('test password')),false);
 console.log('PASS admin sessions, code visibility, QR reuse and invalidation, permission and queue conflicts, confirmations, expiry and logout');
}
main().then(adminChecks).catch(e=>{console.error(e);process.exitCode=1});
