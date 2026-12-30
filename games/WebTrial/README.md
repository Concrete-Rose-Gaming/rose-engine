# Browser trial

One animated 3D model with its shadow, a sprite the arrow keys move, and text, drawn by the engine in a web page through WebGPU.
It is a trial, not a supported way to ship a game: no sound, no saving, no online play, no scenes from Rose Editor.

## Build

1. .NET 11 SDK with `dotnet workload install wasm-tools`. .NET 10's Emscripten (3.1.56) is too old for WebGPU.
2. `cargo install naga-cli`, which turns the shaders into WebGPU's language.
3. SDL's main branch (tried at 9fb01096a56c) with `native/sdl-comparison-samplers.patch`, built with the Emscripten in the .NET workload:
   `emcmake cmake -DCMAKE_BUILD_TYPE=Release -DSDL_WEBGPU=ON -DSDL_SHARED=OFF -DSDL_STATIC=ON -DSDL_PTHREADS=OFF -DSDL_TESTS=OFF`.
4. `ROSE_NAGA=... ROSE_SDL_WEB=.../libSDL3.a DOTNET11=... scripts/build-web-trial.sh`, then serve `artifacts/web-trial/wwwroot`.
   The .NET workload's Emscripten cache is read-only: add `-p:WasmCachePath=<a copy of it>`.

`?args=--toon`, `--crowd 1000`, `--sprites 5000` and `--gpu-debug` in the address change what is drawn.

## What it took

- **Asyncify and .NET.** SDL waits for the browser while it makes the graphics device, which needs Asyncify, and Asyncify breaks .NET's
  start. `native/device.c` makes the device before any C# runs, `native/waits.txt` limits Asyncify to those functions, and
  `native/asyncify.js` keeps it from wrapping .NET's own. After that nothing may wait: a frame that would is not shown.
- **Shadows.** SDL's WebGPU backend has no comparison samplers, which the shadow map needs. The patch adds them.
- **Shaders.** Forge writes WGSL when `ROSE_NAGA` is set. All of the engine's shaders translate, but only those that the trial draws
  with have been run.
- **The loop.** The browser owns it, so `Engine.StartInPage` returns a function that does one frame.
