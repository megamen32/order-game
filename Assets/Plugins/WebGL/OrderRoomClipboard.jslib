mergeInto(LibraryManager.library, {
  OrderCopyRoomCode: function (ptr) {
    var code = UTF8ToString(ptr);
    // Only the shareable room code, never the private player session token.
    if (!/^[0-9A-F]{10}$/.test(code)) return;
    var selectable = function () { window.prompt('Скопируйте код комнаты', code); };
    try {
      if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
        navigator.clipboard.writeText(code).catch(selectable);
      } else {
        selectable();
      }
    } catch (error) {
      selectable();
    }
  }
});
