mergeInto(LibraryManager.library, {
  $OrderArchiveState: { status: 0, bytes: null, generation: 0, cleanup: null },
  OrderArchiveDownload: function (namePtr, contentPtr) {
    var name= UTF8ToString(namePtr);
    if (!/^order-match-[0-9]{8}-[0-9]{6}-[a-f0-9]{8}\.order\.json$/.test(name)) return 0;
    var anchor=null, url=null;
    try {
      url=URL.createObjectURL(new Blob([UTF8ToString(contentPtr)],{type:"application/json;charset=utf-8"}));
      anchor=document.createElement("a");
      anchor.href=url;anchor.download=name;anchor.style.display="none";
      document.body.appendChild(anchor);anchor.click();
      return 1;
    } catch(e) { return 0; }
    finally {
      if(anchor&&anchor.parentNode) anchor.parentNode.removeChild(anchor);
      if(url) setTimeout(function(){URL.revokeObjectURL(url);},1000);
    }
  },
  OrderArchivePick__deps: ["$OrderArchiveState"],
  OrderArchivePick: function (maxBytes) {
    var state=OrderArchiveState;
    if(state.status>0)return 0;
    if(state.cleanup)state.cleanup();
    var generation=++state.generation;
    state.status=-1;state.bytes=null;
    var input=null;
    function cleanup(){if(input&&input.parentNode)input.parentNode.removeChild(input);}
    state.cleanup=cleanup;
    function settle(status, bytes){
      if(state.generation!==generation||state.status!==-1)return;
      state.status=status;state.bytes=bytes||null;cleanup();state.cleanup=null;
    }
    try {
      input=document.createElement("input");input.type="file";input.accept=".json,application/json";input.style.display="none";
      input.addEventListener("cancel",function(){settle(-2);});
      input.addEventListener("change",function(){
        var file=input.files&&input.files[0];
        if(!file){settle(-2);return;}
        if(!file.size||file.size>maxBytes){settle(-3);return;}
        var reader=new FileReader();
        reader.onerror=function(){settle(-3);};
        reader.onload=function(){
          var bytes=new Uint8Array(reader.result);
          if(!bytes.length||bytes.length>maxBytes)settle(-3);else settle(bytes.length,bytes);
        };
        reader.readAsArrayBuffer(file);
      });
      document.body.appendChild(input);input.click();
      return 1;
    } catch(error) {settle(-3);return 0;}
  },
  OrderArchivePoll__deps: ["$OrderArchiveState"],
  OrderArchivePoll: function () {
    var state=OrderArchiveState, status=state.status;
    if(status<-1)state.status=0;
    return status;
  },
  OrderArchiveCopy__deps: ["$OrderArchiveState"],
  OrderArchiveCopy: function (destination,size) {
    var state=OrderArchiveState;
    if(state.status!==size||!state.bytes||size<=0)return 0;
    HEAPU8.set(state.bytes,destination);
    state.status=0;state.bytes=null;
    return size;
  }
});
