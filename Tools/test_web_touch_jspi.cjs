const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const zlib = require('node:zlib');
const path = process.argv[2];
if (!path) throw Error('Pass a generated framework.js.gz');
const source = zlib.gunzipSync(fs.readFileSync(path)).toString('utf8');
const marker = '/* ORDER_TOUCH_JSPI_V1 */';
const start = source.indexOf(marker) >= 0 ? source.indexOf(marker) : source.indexOf('var registerTouchEventCallback=');
const end = source.indexOf(';var _emscripten_set_touchcancel_callback_on_thread=', start);
assert(start >= 0 && end > start, 'touch function not found');
const snippet = source.slice(start, end) + ';globalThis.registerTouch=registerTouchEventCallback;';
function make(native) {
  const memory = new ArrayBuffer(4096);
  const records = [], handlers = [], deferred = [];
  let ctx;
  const read = (event, ptr, user) => {
    const n = ctx.HEAP32[(ptr+8)>>2];
    records.push({event,user,n,ids:Array.from({length:n},(_,i)=>ctx.HEAP32[(ptr+16+i*48)>>2]),x:Array.from({length:n},(_,i)=>ctx.HEAP32[(ptr+16+i*48+12)>>2])});
    return 1;
  };
  ctx={HEAP8:new Int8Array(memory),HEAP32:new Int32Array(memory),HEAPF64:new Float64Array(memory),
    JSEvents:{touchEvent:0,registerOrRemoveHandler:h=>{handlers.push(h);return 0;}},
    _malloc:()=>64,findEventTarget:x=>x,getBoundingClientRect:()=>({left:10,top:20}),
    wasmTable:{get:()=>read},setTimeout,Promise,Array,Object,
    getWasmTableEntry:()=>native?()=>{throw Error('SuspendError: callback executed without promising');}:read,
    WebAssembly:native?{promising:fn=>(...args)=>new Promise(resolve=>setTimeout(()=>resolve(fn(...args)),8))}:{JSPI_emulated:true}
  };
  vm.createContext(ctx);vm.runInContext(snippet,ctx);
  ctx.registerTouch('canvas',123,0,9,22,'touchstart',0);
  ctx.registerTouch('canvas',456,0,9,24,'touchmove',0);
  const E=(id,x)=>{
    const touch={identifier:id,screenX:x,screenY:20,clientX:x,clientY:20,pageX:x,pageY:20};
    return {timeStamp:x,touches:[touch],changedTouches:[touch],targetTouches:[touch],cancelable:true,prevented:false,preventDefault(){this.prevented=true;}};
  };
  return {ctx,handlers,records,E};
}
(async()=>{
  const a=make(true), first=a.E(7,110),second=a.E(8,210);
  a.handlers[0].handlerFunc(first);a.handlers[1].handlerFunc(second);
  assert(first.prevented&&second.prevented,'preventDefault must happen during the event');
  // Mutating the original object after queueing must not mutate delivered data.
  first.touches[0].clientX=999;second.touches[0].clientX=999;
  await new Promise(r=>setTimeout(r,50));
  assert.deepStrictEqual(a.records,[{event:22,user:123,n:1,ids:[7],x:[110]},{event:24,user:456,n:1,ids:[8],x:[210]}]);
  const b=make(false), e=b.E(9,300);b.handlers[0].handlerFunc(e);
  assert(e.prevented && b.records.length===1 && b.records[0].x[0]===300,'legacy synchronous touch must remain unchanged');
  console.log('ORDER_TOUCH_JSPI_OK native queue, event snapshots, cancellation, legacy path');
})().catch(e=>{console.error(e);process.exitCode=1});
