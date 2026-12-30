import { dotnet } from './_framework/dotnet.js';

const says = document.getElementById('says');
const canvas = document.getElementById('canvas');
const arguments_ = new URLSearchParams(location.search).get('args') ?? '';
const began = performance.now();
window.trial = { frames: 0 };
try {
  if (!navigator.gpu) throw new Error('This browser has no WebGPU, or has it turned off, so the engine cannot draw. Try a current Chrome or Edge.');
  const { getAssemblyExports, getConfig, Module } = await dotnet.withModuleConfig({ canvas }).create();
  window.Module = Module; // SDL's own scripts look for it here
  const device = await Module.ccall('rose_make_device', 'number', ['number'], [arguments_.includes('--gpu-debug') ? 1 : 0], { async: true });
  if (!device) throw new Error('SDL could not start: ' + Module.UTF8ToString(Module._rose_problem()));
  const { WebTrial: { Program } } = await getAssemblyExports(getConfig().mainAssemblyName);
  const files = await (await fetch('content/files.json')).json();
  await Promise.all(files.map(async name => {
    const answer = await fetch('content/' + name);
    if (!answer.ok) throw new Error(`${name}: ${answer.status}`);
    Program.Put(name.replace(/\.bin$/, ''), new Uint8Array(await answer.arrayBuffer()));
  }));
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

function fail(e) {
  trial.problem = String(e?.stack ?? e);
  says.textContent = String(e?.message ?? e);
  console.error(e);
}
