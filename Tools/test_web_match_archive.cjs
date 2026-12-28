const fs=require('node:fs');
const vm=require('node:vm');
const assert=require('node:assert/strict');
const lib={}, heap=new Uint8Array(256), made=[], downloads=[], blobs=[], revokes=[];
const strings={10:'order-match-20261229-000000-01234567.order.json',11:'{"text":"Привет"}',12:'../not-safe.json'};
const body={appendChild(el){el.parentNode=this;},removeChild(el){el.parentNode=null;}};
const context={LibraryManager:{library:lib},mergeInto:Object.assign,
  UTF8ToString:p=>strings[p],HEAPU8:heap,Uint8Array,
  document:{body,createElement(tag){
    const events={};
    const el={tag,style:{},click(){if(tag==='a')downloads.push([this.href,this.download]);},
      addEventListener(name,fn){events[name]=fn;},events};
    made.push(el);return el;}},
  Blob:class{constructor(parts,options){blobs.push([parts,options]);}},
  URL:{createObjectURL(){return 'blob:local';},revokeObjectURL(url){revokes.push(url);}},
  setTimeout:f=>f(),FileReader:class{readAsArrayBuffer(file){if(file.error)this.onerror();else {this.result=file.bytes.buffer;this.onload();}}}};
vm.runInNewContext(fs.readFileSync('Assets/Plugins/WebGL/OrderMatchArchive.jslib','utf8'),context);
context.OrderArchiveState=lib.$OrderArchiveState;
assert.equal(lib.OrderArchiveDownload(10,11),1);
assert.deepEqual(downloads,[['blob:local',strings[10]]]);
assert.equal(blobs[0][0][0],strings[11]);assert.deepEqual(revokes,['blob:local']);
assert.equal(lib.OrderArchiveDownload(12,11),0);
assert.equal(lib.OrderArchivePick(100),1);assert.equal(lib.OrderArchivePoll(),-1);
const bytes=new TextEncoder().encode(strings[11]);let picker=made.at(-1);
picker.files=[{size:bytes.length,bytes}];picker.events.change();
assert.equal(lib.OrderArchivePoll(),bytes.length);assert.equal(lib.OrderArchiveCopy(20,bytes.length),bytes.length);
assert.deepEqual(heap.slice(20,20+bytes.length),bytes);assert.equal(lib.OrderArchivePoll(),0);
assert.equal(lib.OrderArchivePick(1),1);picker=made.at(-1);picker.files=[{size:bytes.length,bytes}];picker.events.change();
assert.equal(lib.OrderArchivePoll(),-3);assert.equal(lib.OrderArchivePoll(),0);
assert.equal(lib.OrderArchivePick(100),1);picker=made.at(-1);picker.events.cancel();
assert.equal(lib.OrderArchivePoll(),-2);assert.equal(lib.OrderArchivePoll(),0);
assert.equal(lib.OrderArchivePick(100),1);const abandoned=made.at(-1);
assert.equal(lib.OrderArchivePick(100),1);assert.equal(abandoned.parentNode,null);
abandoned.files=[{size:bytes.length,bytes}];abandoned.events.change();assert.equal(lib.OrderArchivePoll(),-1);
picker=made.at(-1);picker.files=[{size:bytes.length,bytes,error:true}];picker.events.change();
assert.equal(lib.OrderArchivePoll(),-3);
console.log('ORDER_WEB_MATCH_ARCHIVE_OK download/import/UTF8/limits/cancel/reopen');
