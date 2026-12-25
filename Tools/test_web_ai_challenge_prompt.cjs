const fs=require('node:fs');
const vm=require('node:vm');
const assert=require('node:assert/strict');
const source=fs.readFileSync('Assets/Plugins/WebGL/OrderRoomClipboard.jslib','utf8');
const challenge='ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmno_-';
assert.equal(challenge.length,43);
function exercise(answer,current='',throws=false,writeThrows=false){
  const lib={},prompts=[],allocations=[],writes=[],frees=[];
  vm.runInNewContext(source,{
    LibraryManager:{library:lib},mergeInto:Object.assign,UTF8ToString:()=>current,
    navigator:{},window:{prompt(title,initial){prompts.push({title,initial});if(throws)throw Error('prompt blocked');return answer;}},
    _malloc(size){allocations.push(size);return 101;},
    stringToUTF8(text,ptr,size){if(writeThrows)throw Error('encoding failed');writes.push({text,ptr,size});},
    _free(ptr){frees.push(ptr);},
  });
  const result=lib.OrderPromptAiChallenge(1);
  return {result,prompts,allocations,writes,frees};
}
let valid=exercise(challenge);
assert.equal(valid.result,101);
assert.deepEqual(valid.allocations,[44]);
assert.deepEqual(valid.writes,[{text:challenge,ptr:101,size:44}]);
assert.deepEqual(valid.frees,[]);
assert.equal(valid.prompts[0].initial,'');
assert.equal(exercise(challenge,challenge).prompts[0].initial,challenge);
assert.equal(exercise(challenge,'not a valid challenge').prompts[0].initial,'');
for(const invalid of [null,'',challenge+'\n',challenge.slice(1),challenge+'x','Я'.repeat(43),' '+challenge.slice(1),123]){
  const r=exercise(invalid,challenge);assert.equal(r.result,0);assert.deepEqual(r.allocations,[]);assert.deepEqual(r.writes,[]);
}
const blocked=exercise(challenge,challenge,true);assert.equal(blocked.result,0);assert.deepEqual(blocked.allocations,[]);
const failedWrite=exercise(challenge,'',false,true);assert.equal(failedWrite.result,0);assert.deepEqual(failedWrite.frees,[101]);
console.log('ORDER_WEB_AI_CHALLENGE_PROMPT_OK 16 checks');
