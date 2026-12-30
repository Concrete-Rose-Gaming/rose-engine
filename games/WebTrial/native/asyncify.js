// Asyncify puts a JavaScript function around everything the program exports, and .NET needs the real ones. Only
// rose_make_device waits, so only that gets one. (An Emscripten library: this runs while linking.)
LibraryManager.library['$Asyncify'].instrumentWasmExports = function(exports) {
  var all = Object.assign({}, exports);
  all['rose_make_device'] = Asyncify.instrumentFunction(exports['rose_make_device']);
  return all;
};
