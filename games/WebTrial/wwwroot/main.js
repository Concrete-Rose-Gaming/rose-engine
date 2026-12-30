import { dotnet } from './_framework/dotnet.js';

const says = document.getElementById('says');
const canvas = document.getElementById('canvas');
const arguments_ = new URLSearchParams(location.search).get('args') ?? '';
const began = performance.now();
window.trial = { frames: 0 };
try {
  await checkGraphics();
  const { getAssemblyExports, getConfig, Module } = await dotnet.withModuleConfig({ canvas }).create();
  window.Module = Module; // SDL's own scripts look for it here
  const device = await Module.ccall('rose_make_device', 'number', ['number'], [arguments_.includes('--gpu-debug') ? 1 : 0], { async: true });
  if (!device) throw new Error('SDL could not start: ' + Module.UTF8ToString(Module._rose_problem()));
  const { WebTrial: { Program } } = await getAssemblyExports(getConfig().mainAssemblyName);
  // One JSON file of base64: some hosts give .bin files only to people who are signed in.
  const files = await (await fetch('content.json')).json();
  for (const { name, data } of files) Program.Put(name, Uint8Array.from(atob(data), c => c.charCodeAt(0)));
  Program.Start(device, innerWidth, innerHeight, arguments_);
  trial.loaded = performance.now() - began;
  let since = performance.now();
  const frame = () => {
    try {
      if (!Program.Step()) return;
    } catch (e) { fail(e); return; }
    trial.frames++;
    const now = performance.now();
    if (now - since > 1000) {
      const [ms, frames] = Program.Took().split(' ');
      trial.fps = frames * 1000 / (now - since);
      trial.ms = +ms;
      says.textContent = `${trial.fps.toFixed(0)} frames a second, ${ms} ms of work each`;
      since = now;
    }
    requestAnimationFrame(frame);
  };
  requestAnimationFrame(frame);
} catch (e) { fail(e); }

// SDL only says that WebGPU is "unsupported", so find out why first.
async function checkGraphics() {
  const linux = /Linux/.test(navigator.userAgent) && !/Android/.test(navigator.userAgent);
  const hint = linux
    ? ' On Linux, browsers still turn WebGPU off for many graphics cards. The same page may work on a Windows computer or a Mac.'
    : ' Try a current Chrome or Edge, with hardware acceleration turned on in its settings.';
  if (!navigator.gpu) throw new Error('This browser has no WebGPU, or has it turned off, so the engine cannot draw.' + hint);
  const adapter = await navigator.gpu.requestAdapter({ powerPreference: 'high-performance' });
  if (!adapter) throw new Error('This browser has WebGPU, but will not use it with this graphics card.' + hint);
  // What SDL's WebGPU backend refuses to start without.
  const missing = ['depth32float-stencil8', 'rg11b10ufloat-renderable', 'indirect-first-instance', 'core-features-and-limits', 'depth-clip-control']
    .filter(f => !adapter.features.has(f));
  const { vendor, architecture } = adapter.info ?? {};
  if (missing.length) throw new Error(`This graphics card (${vendor} ${architecture}) or browser lacks: ${missing.join(', ')}.`);
}

function fail(e) {
  trial.problem = String(e?.stack ?? e);
  says.textContent = String(e?.message ?? e);
  console.error(e);
}
