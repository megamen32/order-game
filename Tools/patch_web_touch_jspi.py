"""Unity 7 / Emscripten JSPI: enter native touch callbacks through promising().

The native callback table entry is not an async export. Calling it directly
can raise Safari SuspendError when an imported invoke_* is suspending.
Keep the old synchronous/emulated path and serialize native events because
Emscripten uses one shared Wasm memory buffer for all touch events.
"""
from pathlib import Path
import gzip

MARKER = '/* ORDER_TOUCH_JSPI_V1 */'
START = 'var registerTouchEventCallback='
END = ';var _emscripten_set_touchcancel_callback_on_thread='
HANDLER = 'var touchEventHandlerFunc=e=>{'
RECT = 'var targetRect=getBoundingClientRect(target);'
CALL = 'if(getWasmTableEntry(callbackfunc)(eventTypeId,touchEvent,userData))e.preventDefault()'
LISTENER = 'eventHandler.target.addEventListener(eventHandler.eventTypeString,eventHandler.eventListenerFunc,eventHandler.useCapture)'
HELPERS = MARKER + (
    'var orderTouchTail=null,orderTouchPromises=new WeakMap;'
    'function orderTouchEnqueue(run){let result;'
    'if(orderTouchTail)result=orderTouchTail.then(run);'
    'else{try{result=Promise.resolve(run())}catch(error){result=Promise.reject(error)}}'
    'let tail=result.catch(error=>{setTimeout(()=>{throw error},0)}).finally(()=>{if(orderTouchTail===tail)orderTouchTail=null});'
    'orderTouchTail=tail}'
    'function orderTouchSnapshot(e){const copy=list=>Array.from(list||[],t=>({identifier:t.identifier,'
    'screenX:t.screenX,screenY:t.screenY,clientX:t.clientX,clientY:t.clientY,pageX:t.pageX,pageY:t.pageY}));'
    'return {timeStamp:e.timeStamp,ctrlKey:e.ctrlKey,shiftKey:e.shiftKey,altKey:e.altKey,metaKey:e.metaKey,'
    'touches:copy(e.touches),changedTouches:copy(e.changedTouches),targetTouches:copy(e.targetTouches)}}'
    'function orderTouchCall(callbackfunc,eventTypeId,touchEvent,userData){'
    'const raw=wasmTable.get(callbackfunc);let fn=orderTouchPromises.get(raw);'
    'if(!fn){fn=WebAssembly.promising(raw);orderTouchPromises.set(raw,fn)}'
    'return fn(eventTypeId,touchEvent,userData)}'
)
WRAPPER = (
    'var touchEventHandlerFunc=e=>{'
    'if(typeof WebAssembly.promising==="function"&&!WebAssembly.JSPI_emulated){'
    'if(e.cancelable!==false)e.preventDefault();'
    'const snapshot=orderTouchSnapshot(e),rect=getBoundingClientRect(target);'
    'orderTouchEnqueue(()=>orderInvokeTouch(snapshot,{left:rect.left,top:rect.top},true));'
    '}else orderInvokeTouch(e,null,false)};'
    'var orderInvokeTouch=(e,orderRect,orderAsync)=>{'
)

def replace_once(text, old, new):
    if text.count(old) != 1:
        raise RuntimeError('Unity touch JSPI signature changed: '+old[:70])
    return text.replace(old,new,1)

def patch_source(text):
    if MARKER in text:
        if text.count(MARKER)!=1: raise RuntimeError('duplicate touch JSPI patch')
        return text
    # Older Unity runtimes with no JSPI do not need this patch.
    if 'WebAssembly.promising' not in text or 'WebAssembly.Suspending' not in text:
        return text
    if text.count(START)!=1 or text.count(END)!=1:
        raise RuntimeError('Unity JSPI touch callback not uniquely identified')
    start=text.index(START); end=text.index(END,start)
    fn=text[start:end]
    fn=replace_once(fn,HANDLER,WRAPPER)
    fn=replace_once(fn,RECT,'var targetRect=orderRect||getBoundingClientRect(target);')
    fn=replace_once(fn,CALL,'if(orderAsync)return orderTouchCall(callbackfunc,eventTypeId,touchEvent,userData);'+CALL)
    text=text[:start]+HELPERS+fn+text[end:]
    # Native touch prevention must occur synchronously even on browsers that
    # make root-level touch listeners passive by default.
    text=replace_once(text,LISTENER,'eventHandler.target.addEventListener(eventHandler.eventTypeString,eventHandler.eventListenerFunc,eventHandler.eventTypeString.startsWith("touch")?{capture:eventHandler.useCapture,passive:false}:eventHandler.useCapture)')
    return text

def patch_frameworks(root:Path):
    for path in (root/'Build').glob('*.framework.js.gz'):
        before=gzip.decompress(path.read_bytes()).decode('utf-8')
        after=patch_source(before)
        if before!=after:
            tmp=path.with_name(path.name+'.tmp')
            tmp.write_bytes(gzip.compress(after.encode('utf-8'),compresslevel=9,mtime=0))
            tmp.replace(path)

if __name__=='__main__':
    import sys
    patch_frameworks(Path(sys.argv[1]))
