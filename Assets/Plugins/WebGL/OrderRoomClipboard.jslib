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
  },
  OrderPromptAiChallenge: function (ptr) {
    // The user explicitly opens a native browser input dialog. Never read the
    // clipboard here: ordinary typing/paste is performed by the user.
    var current = ptr ? UTF8ToString(ptr) : '';
    var valid = function (value) {
      return typeof value === 'string' && value.length === 43 && /^[A-Za-z0-9_-]{43}$/.test(value);
    };
    try {
      var answer = window.prompt('Введите или вставьте код MCP-сессии выбранного ИИ (43 символа)', valid(current) ? current : '');
      if (!valid(answer)) return 0;
      // Strict ASCII means exactly 43 UTF-8 bytes plus terminator. Unity's
      // IL2CPP string-return interop owns and frees this _malloc buffer.
      var buffer = _malloc(44);
      if (!buffer) return 0;
      try {
        stringToUTF8(answer, buffer, 44);
        return buffer;
      } catch (error) {
        _free(buffer);
        return 0;
      }
    } catch (error) {
      return 0;
    }
  }
});
