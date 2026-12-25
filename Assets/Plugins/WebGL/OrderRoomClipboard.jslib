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
  },
  OrderCopyAiGrant: function (ptr) {
    var share = UTF8ToString(ptr);
    // A raw 43-character player bearer is never a supported clipboard value.
    if (share.length !== 'ORDER-AI-GRANT:'.length + 10 + 1 + 43 || !/^ORDER-AI-GRANT:[0-9A-F]{10}:[A-Za-z0-9_-]{43}$/.test(share)) return;
    var selectable = function () { window.prompt('Скопируйте разрешение только для выбранного ИИ-соперника', share); };
    try {
      if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
        navigator.clipboard.writeText(share).catch(selectable);
      } else {
        selectable();
      }
    } catch (error) {
      selectable();
    }
  }
});
