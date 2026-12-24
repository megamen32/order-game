const fs=require('node:fs');
const vm=require('node:vm');
const assert=require('node:assert/strict');
const code='A123BCD456';
const source=fs.readFileSync('Assets/Plugins/WebGL/OrderRoomClipboard.jslib','utf8');
async function exercise(clipboard,value=code){
  const writes=[],prompts=[];const lib={};
  vm.runInNewContext(source,{LibraryManager:{library:lib},mergeInto:Object.assign,UTF8ToString:()=>value,navigator:{clipboard:clipboard?{writeText(text){writes.push(text);return clipboard();}}:undefined},window:{prompt(title,text){prompts.push(text);}}});
  lib.OrderCopyRoomCode(1); await new Promise(setImmediate); return {writes,prompts};
}
(async()=>{
 assert.deepEqual(await exercise(()=>Promise.resolve()),{writes:[code],prompts:[]});
 assert.deepEqual(await exercise(()=>Promise.reject(new Error('denied'))),{writes:[code],prompts:[code]});
 assert.deepEqual(await exercise(null),{writes:[],prompts:[code]});
 assert.deepEqual(await exercise(()=>{throw new Error('denied')}),{writes:[code],prompts:[code]});
 assert.deepEqual(await exercise(()=>Promise.resolve(),'not room code'),{writes:[],prompts:[]});
 console.log('ORDER_WEB_CLIPBOARD_OK 5 checks');
})().catch(err=>{console.error(err);process.exit(1)});
