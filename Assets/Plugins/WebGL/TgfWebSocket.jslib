mergeInto(LibraryManager.library, {
  $TGFWebSockets: {
    nextHandle: 1,
    sockets: {},
    invokeText: function(callback, signature, ownerId, socketHandle, text, code) {
      var pointer = stringToNewUTF8(text || "");
      try {
        if (signature === "error") {
          {{{ makeDynCall('viip', 'callback') }}}(ownerId, socketHandle, pointer);
        } else {
          {{{ makeDynCall('viiip', 'callback') }}}(ownerId, socketHandle, code, pointer);
        }
      } finally {
        _free(pointer);
      }
    }
  },

  TGF_WebSocket_Create__deps: ['$TGFWebSockets'],
  TGF_WebSocket_Create: function(endpointPointer, ownerId, openCallback, messageCallback, errorCallback, closeCallback) {
    var endpoint = UTF8ToString(endpointPointer);
    var handle = TGFWebSockets.nextHandle++;
    var socket;
    try {
      socket = new WebSocket(endpoint);
    } catch (error) {
      return -1;
    }

    socket.binaryType = 'arraybuffer';
    TGFWebSockets.sockets[handle] = socket;
    socket.onopen = function() {
      {{{ makeDynCall('vii', 'openCallback') }}}(ownerId, handle);
    };
    socket.onmessage = function(event) {
      if (!(event.data instanceof ArrayBuffer)) {
        TGFWebSockets.invokeText(errorCallback, "error", ownerId, handle, "服务器返回了非二进制 WebSocket 帧。", 0);
        return;
      }
      var bytes = new Uint8Array(event.data);
      var pointer = _malloc(bytes.length);
      try {
        HEAPU8.set(bytes, pointer);
        {{{ makeDynCall('viipi', 'messageCallback') }}}(ownerId, handle, pointer, bytes.length);
      } finally {
        _free(pointer);
      }
    };
    socket.onerror = function() {
      TGFWebSockets.invokeText(errorCallback, "error", ownerId, handle, "浏览器 WebSocket 传输错误。", 0);
    };
    socket.onclose = function(event) {
      delete TGFWebSockets.sockets[handle];
      TGFWebSockets.invokeText(closeCallback, "close", ownerId, handle, event.reason || "", event.code || 1006);
    };
    return handle;
  },

  TGF_WebSocket_Send__deps: ['$TGFWebSockets'],
  TGF_WebSocket_Send: function(socketHandle, dataPointer, length) {
    var socket = TGFWebSockets.sockets[socketHandle];
    if (!socket || socket.readyState !== WebSocket.OPEN || length <= 0) {
      return -1;
    }
    try {
      var copy = HEAPU8.slice(dataPointer, dataPointer + length);
      socket.send(copy.buffer);
      return 0;
    } catch (error) {
      return -2;
    }
  },

  TGF_WebSocket_Close__deps: ['$TGFWebSockets'],
  TGF_WebSocket_Close: function(socketHandle, code) {
    var socket = TGFWebSockets.sockets[socketHandle];
    if (!socket) {
      return -1;
    }
    try {
      socket.close(code || 1000, "客户端主动断开");
      return 0;
    } catch (error) {
      return -2;
    }
  },

  TGF_WebSocket_Destroy__deps: ['$TGFWebSockets'],
  TGF_WebSocket_Destroy: function(socketHandle) {
    var socket = TGFWebSockets.sockets[socketHandle];
    if (!socket) {
      return;
    }
    socket.onopen = null;
    socket.onmessage = null;
    socket.onerror = null;
    socket.onclose = null;
    if (socket.readyState === WebSocket.OPEN || socket.readyState === WebSocket.CONNECTING) {
      socket.close(1000, "客户端释放传输");
    }
    delete TGFWebSockets.sockets[socketHandle];
  }
});
