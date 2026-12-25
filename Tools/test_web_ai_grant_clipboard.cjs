const fs=require('node:fs');
const vm=require('node:vm');
const assert=require('node:assert/strict');
const room='A123BCD456';
const grant='A'.repeat(43);
const share=`ORDER-AI-GRANT:${room}:${grant}`;
const source=fs.readFileSync('Assets/Plugins/WebGL/OrderRoomClipboard.jslib','utf8');
async function exercise(clipboard,value=share){
  const writes=[],prompts=[];const lib={};
  vm.runInNewContext(source,{LibraryManager:{library:lib},mergeInto:Object.assign,UTF8ToString:()=>value,navigator:{clipboard:clipboard?{writeText(text){writes.push(text);return clipboard();}}:undefined},window:{prompt(title,text){prompts.push(text);}}});
  lib.OrderCopyAiGrant(1); await new Promise(setImmediate); return {writes,prompts};
}
(async()=>{
  assert.deepEqual(await exercise(()=>Promise.resolve()),{writes:[share],prompts:[]});
  assert.deepEqual(await exercise(()=>Promise.reject(new Error('denied'))),{writes:[share],prompts:[share]});
  assert.deepEqual(await exercise(null),{writes:[],prompts:[share]});
  assert.deepEqual(await exercise(()=>{throw new Error('denied')}),{writes:[share],prompts:[share]});
  for(const invalid of [grant,room,'https://example.invalid/?token='+grant,share+'\n',share+'x',share.replace(room,'BAD'),share.replace(grant,'secret')]) {
    assert.deepEqual(await exercise(()=>Promise.resolve(),invalid),{writes:[],prompts:[]});
  }
  console.log('ORDER_WEB_AI_GRANT_CLIPBOARD_OK 11 checks');
})().catch(err=>{console.error(err);process.exit(1)});
