// Test the offline report with local data and a minimal DOM, with no browser/network.
const fs=require("node:fs"),vm=require("node:vm"),assert=require("node:assert/strict");
const v=fs.readFileSync('VERSION','utf8').trim();
const html=fs.readFileSync(process.argv[2]||'release/'+v+'/Mainithm-audio-'+v+'.html','utf8');
const items={};
function get(id){return items[id]??={children:[],value:'',checked:false,hidden:false,innerHTML:'',textContent:''}}
get('data').textContent=html.match(/<script id="data"[^>]*>([\s\S]*?)<\/script>/)[1];
const ctx=vm.createContext({document:{getElementById:get,querySelector:get}});
const check=code=>vm.runInContext(code,ctx,{timeout:4000});
check(html.match(/<script>([\s\S]*?)<\/script>/)[1]);
assert.match(get('counter').textContent,/717 \/ 717/);
assert.match(get('detail').innerHTML,/16\.939/);
get('over').checked=true;check('draw()');assert.match(get('counter').textContent,/144 \//);
check('filter="cut";draw()');assert.match(get('counter').textContent,/108 \//);
check('reset()');
for(const [str,n,expected] of [['solips',1,'2477'],['A102',1,'3067'],['A112',3,'3083'],['tiamat',1,'852']]){
 get('q').value=str;check('draw()');assert.equal(get('counter').textContent.split(' ')[1],String(n));assert.ok(get('rows').innerHTML.includes(expected))
}
assert.match(get('detail').innerHTML,/-1117 ms/);
check('for (const x of data) {show(x); if(/NaN|undefined|Infinity/.test($("detail").innerHTML.replaceAll(x.name,"")))throw Error(x.name)}');
console.log('PASS 717 details, filters, aliases, A102/A112, duration and representative time shifts');
