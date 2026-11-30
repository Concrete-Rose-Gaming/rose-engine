using System.Numerics;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using Rose.Assets;
using Rose.Gpu;
using Rose.Render;
using SDL3;

namespace Rose.Tools;

/// <summary>
/// Dear ImGui on SDL3 and SDL_GPU: feeds SDL input to ImGui and draws its triangle lists into the
/// engine's render pass. Supports ImGui 1.92's dynamic textures (the font atlas grows as glyphs are
/// used), and any engine texture can be shown with <see cref="TextureRef"/>.
/// </summary>
public sealed unsafe class ImGuiBackend : IDisposable
{
    private readonly GpuDevice _device;
    private readonly nint _window;
    private readonly ImGuiContextPtr _context;
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    private readonly HashSet<nint> _ownedTextures = new();
    private nint _vertexShader, _fragmentShader, _sampler, _nearestSampler;
    private byte[] _textureScratch = [];
    private bool _disposed;
    private nint _vertexBuffer, _indexBuffer;
    private uint _vertexCapacity, _indexCapacity;
    private byte[] _vertexScratch = [];
    private byte[] _indexScratch = [];
    private bool _hasFrame;
    private bool _textInput;

    [StructLayout(LayoutKind.Sequential)]
    private struct Uniforms
    {
        public Vector2 Scale;
        public Vector2 Translate;
    }

    public ImGuiBackend(GpuDevice device, nint window, AssetStore assets, IReadOnlyList<SDL.GPUTextureFormat> targetFormats)
    {
        _device = device;
        _window = window;
        _context = ImGui.CreateContext();
        ImGui.SetCurrentContext(_context);
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null; // no imgui.ini dropped in the working directory
            // No keyboard nav: with it ImGui claims every key whenever one of its windows has focus (which
            // is from the first frame), so Escape and the game's keys stop working. Keys go to ImGui only
            // while a widget is active or a text field has focus.
            // Misuse of the ImGui API (an exception between Begin and End) is recovered and logged rather
            // than hitting a native assert that aborts the process.
            io.ConfigErrorRecoveryEnableAssert = false;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset | ImGuiBackendFlags.RendererHasTextures;
            ImGui.StyleColorsDark();
            var style = ImGui.GetStyle();
            style.WindowRounding = 4;
            style.FrameRounding = 3;

            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/imgui.vert"), "imgui.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/imgui.frag"), "imgui.frag");
            var samplerInfo = new SDL.GPUSamplerCreateInfo
            {
                MinFilter = SDL.GPUFilter.Linear, MagFilter = SDL.GPUFilter.Linear, MipmapMode = SDL.GPUSamplerMipmapMode.Linear,
                AddressModeU = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeV = SDL.GPUSamplerAddressMode.ClampToEdge,
                AddressModeW = SDL.GPUSamplerAddressMode.ClampToEdge,
            };
            _sampler = Sdl(SDL.CreateGPUSampler(device.Handle, in samplerInfo), "SDL_CreateGPUSampler(imgui)");
            // Engine textures shown in the tools (asset previews) sample like the game does: nearest.
            samplerInfo.MinFilter = samplerInfo.MagFilter = SDL.GPUFilter.Nearest;
            samplerInfo.MipmapMode = SDL.GPUSamplerMipmapMode.Nearest;
            _nearestSampler = Sdl(SDL.CreateGPUSampler(device.Handle, in samplerInfo), "SDL_CreateGPUSampler(imgui nearest)");
            // Pipelines exist before any frame so nothing that can fail runs inside an open render pass.
            foreach (var f in targetFormats) Pipeline(f);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public ImGuiIOPtr IO => ImGui.GetIO();

    /// <summary>Show an engine texture in ImGui (ImGui.Image).</summary>
    public static ImTextureRef TextureRef(Texture texture) => new() { TexID = new ImTextureID(texture.Handle) };

    // ---- input ----

    /// <summary>Feed one SDL event. Returns true when ImGui wants it (the game should not react to it).</summary>
    public bool ProcessEvent(in SDL.Event e)
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        switch ((SDL.EventType)e.Type)
        {
            case SDL.EventType.MouseMotion:
                io.AddMousePosEvent(e.Motion.X, e.Motion.Y);
                return io.WantCaptureMouse;
            case SDL.EventType.MouseButtonDown:
            case SDL.EventType.MouseButtonUp:
                var button = e.Button.Button switch { 1 => 0, 3 => 1, 2 => 2, 4 => 3, 5 => 4, _ => -1 };
                if (button >= 0) io.AddMouseButtonEvent(button, e.Button.Down);
                return io.WantCaptureMouse;
            case SDL.EventType.MouseWheel:
                io.AddMouseWheelEvent(-e.Wheel.X, e.Wheel.Y);
                return io.WantCaptureMouse;
            case SDL.EventType.KeyDown:
            case SDL.EventType.KeyUp:
                var mod = e.Key.Mod;
                io.AddKeyEvent(ImGuiKey.ModCtrl, (mod & SDL.Keymod.Ctrl) != 0);
                io.AddKeyEvent(ImGuiKey.ModShift, (mod & SDL.Keymod.Shift) != 0);
                io.AddKeyEvent(ImGuiKey.ModAlt, (mod & SDL.Keymod.Alt) != 0);
                io.AddKeyEvent(ImGuiKey.ModSuper, (mod & SDL.Keymod.GUI) != 0);
                var key = MapKey(e.Key.Key, e.Key.Scancode);
                if (key != ImGuiKey.None) io.AddKeyEvent(key, e.Key.Down);
                return io.WantCaptureKeyboard;
            case SDL.EventType.TextInput:
                if (e.Text.Text != 0) io.AddInputCharactersUTF8((byte*)e.Text.Text);
                return io.WantCaptureKeyboard;
            case SDL.EventType.WindowFocusGained:
                io.AddFocusEvent(true);
                return false;
            case SDL.EventType.WindowFocusLost:
                io.AddFocusEvent(false);
                return false;
            case SDL.EventType.WindowMouseLeave:
                io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
                return false;
        }
        return false;
    }

    /// <summary>Forget held keys and buttons (input was not delivered for a while).</summary>
    public void ResetInput()
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.ClearEventsQueue();
        io.ClearInputKeys();
        io.ClearInputMouse();
    }

    // ---- frame ----

    public void NewFrame(float deltaSeconds)
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        SDL.GetWindowSize(_window, out var w, out var h);
        SDL.GetWindowSizeInPixels(_window, out var pw, out var ph);
        io.DisplaySize = new Vector2(w, h);
        io.DisplayFramebufferScale = w > 0 && h > 0 ? new Vector2((float)pw / w, (float)ph / h) : Vector2.One;
        io.DeltaTime = deltaSeconds > 1e-5f ? deltaSeconds : 1e-5f;
        ImGui.NewFrame();
        _hasFrame = true;
    }

    /// <summary>Finish the frame's UI. Draw data then waits for <see cref="Upload"/> and <see cref="Draw"/>.</summary>
    public void EndFrame()
    {
        if (!_hasFrame) return;
        ImGui.Render();
        // Text input (IME, on-screen keyboards) only while a text field has focus.
        var want = ImGui.GetIO().WantTextInput;
        if (want != _textInput)
        {
            if (want) SDL.StartTextInput(_window); else SDL.StopTextInput(_window);
            _textInput = want;
        }
    }

    /// <summary>Drop the frame's draw data (the tools were hidden this frame).</summary>
    public void SkipFrame()
    {
        if (_hasFrame) { ImGui.SetCurrentContext(_context); ImGui.EndFrame(); }
        _hasFrame = false;
        // Hidden tools never want text input (an IME or on-screen keyboard would stay up).
        if (_textInput) { SDL.StopTextInput(_window); _textInput = false; }
    }

    public bool HasDrawData => _hasFrame;

    public void Upload(StagingUploader uploader)
    {
        if (!_hasFrame) return;
        ImGui.SetCurrentContext(_context);
        var data = ImGui.GetDrawData();
        UpdateTextures(data, uploader);
        if (data.TotalVtxCount == 0) return;

        var vtxBytes = data.TotalVtxCount * sizeof(ImDrawVert);
        var idxBytes = data.TotalIdxCount * sizeof(ushort);
        EnsureBuffer(ref _vertexBuffer, ref _vertexCapacity, (uint)vtxBytes, SDL.GPUBufferUsageFlags.Vertex, "imgui vertices");
        EnsureBuffer(ref _indexBuffer, ref _indexCapacity, (uint)((idxBytes + 3) & ~3), SDL.GPUBufferUsageFlags.Index, "imgui indices");
        if (_vertexScratch.Length < vtxBytes) _vertexScratch = new byte[vtxBytes * 2];
        if (_indexScratch.Length < idxBytes + 4) _indexScratch = new byte[idxBytes * 2 + 4];
        int vo = 0, io = 0;
        for (var n = 0; n < data.CmdListsCount; n++)
        {
            var list = data.CmdLists.Data[n];
            var v = new ReadOnlySpan<byte>(list.VtxBuffer.Data, list.VtxBuffer.Size * sizeof(ImDrawVert));
            var i = new ReadOnlySpan<byte>(list.IdxBuffer.Data, list.IdxBuffer.Size * sizeof(ushort));
            v.CopyTo(_vertexScratch.AsSpan(vo));
            i.CopyTo(_indexScratch.AsSpan(io));
            vo += v.Length;
            io += i.Length;
        }
        uploader.UploadBuffer(_vertexBuffer, 0, _vertexScratch.AsSpan(0, vo));
        uploader.UploadBuffer(_indexBuffer, 0, _indexScratch.AsSpan(0, (io + 3) & ~3));
    }

    public void Draw(nint commandBuffer, nint pass, SDL.GPUTextureFormat format, uint width, uint height)
    {
        if (!_hasFrame || _vertexBuffer == 0) return;
        ImGui.SetCurrentContext(_context);
        var data = ImGui.GetDrawData();
        if (data.TotalVtxCount == 0 || data.DisplaySize.X <= 0 || data.DisplaySize.Y <= 0) return;
        if (!_pipelines.TryGetValue(format, out var pipeline)) return; // a target we did not prepare for

        SDL.BindGPUGraphicsPipeline(pass, pipeline);
        var viewport = new SDL.GPUViewport { X = 0, Y = 0, W = width, H = height, MinDepth = 0, MaxDepth = 1 };
        SDL.SetGPUViewport(pass, in viewport);
        var vb = new SDL.GPUBufferBinding { Buffer = _vertexBuffer, Offset = 0 };
        SDL.BindGPUVertexBuffers(pass, 0, (nint)(&vb), 1);
        var ib = new SDL.GPUBufferBinding { Buffer = _indexBuffer, Offset = 0 };
        SDL.BindGPUIndexBuffer(pass, in ib, SDL.GPUIndexElementSize.IndexElementSize16Bit);

        // ImGui pixels (y down, origin DisplayPos) to clip space.
        var u = new Uniforms
        {
            Scale = new Vector2(2f / data.DisplaySize.X, -2f / data.DisplaySize.Y),
            Translate = new Vector2(-1f - data.DisplayPos.X * 2f / data.DisplaySize.X, 1f + data.DisplayPos.Y * 2f / data.DisplaySize.Y),
        };
        SDL.PushGPUVertexUniformData(commandBuffer, 0, (nint)(&u), (uint)sizeof(Uniforms));

        // The target may differ in size from the window (a capture): scale clip rects to it.
        var scale = new Vector2(width / data.DisplaySize.X, height / data.DisplaySize.Y);
        var clipOff = data.DisplayPos;
        nint boundTexture = -1;
        int globalVtx = 0, globalIdx = 0;
        for (var n = 0; n < data.CmdListsCount; n++)
        {
            var list = data.CmdLists.Data[n];
            for (var c = 0; c < list.CmdBuffer.Size; c++)
            {
                var cmd = &list.CmdBuffer.Data[c];
                if (cmd->UserCallback != null) continue; // no callbacks in the engine's tools
                var min = (new Vector2(cmd->ClipRect.X, cmd->ClipRect.Y) - clipOff) * scale;
                var max = (new Vector2(cmd->ClipRect.Z, cmd->ClipRect.W) - clipOff) * scale;
                min = Vector2.Max(min, Vector2.Zero);
                max = Vector2.Min(max, new Vector2(width, height));
                if (max.X <= min.X || max.Y <= min.Y) continue;
                var rect = new SDL.Rect { X = (int)min.X, Y = (int)min.Y, W = (int)(max.X - min.X), H = (int)(max.Y - min.Y) };
                SDL.SetGPUScissor(pass, in rect);

                var texture = (nint)(ulong)new ImDrawCmdPtr(cmd).GetTexID().Handle;
                if (texture == 0) continue;
                if (texture != boundTexture)
                {
                    var sampler = _ownedTextures.Contains(texture) ? _sampler : _nearestSampler;
                    var binding = new SDL.GPUTextureSamplerBinding { Texture = texture, Sampler = sampler };
                    SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&binding), 1);
                    boundTexture = texture;
                }
                SDL.DrawGPUIndexedPrimitives(pass, cmd->ElemCount, 1, (uint)(globalIdx + (int)cmd->IdxOffset), globalVtx + (int)cmd->VtxOffset, 0);
            }
            globalVtx += list.VtxBuffer.Size;
            globalIdx += list.IdxBuffer.Size;
        }
        var full = new SDL.Rect { X = 0, Y = 0, W = (int)width, H = (int)height };
        SDL.SetGPUScissor(pass, in full);
    }

    // ---- textures (ImGui 1.92 protocol) ----

    private void UpdateTextures(ImDrawDataPtr data, StagingUploader uploader)
    {
        var textures = data.Handle->Textures;
        if (textures == null) return;
        for (var i = 0; i < textures->Size; i++)
        {
            var tex = textures->Data[i];
            switch (tex.Status)
            {
                case ImTextureStatus.WantCreate:
                {
                    if (tex.Format != ImTextureFormat.Rgba32) throw new InvalidOperationException($"ImGui texture format {tex.Format} is not supported");
                    var info = new SDL.GPUTextureCreateInfo
                    {
                        Type = SDL.GPUTextureType.TextureType2D, Format = SDL.GPUTextureFormat.R8G8B8A8Unorm,
                        Usage = SDL.GPUTextureUsageFlags.Sampler, Width = (uint)tex.Width, Height = (uint)tex.Height,
                        LayerCountOrDepth = 1, NumLevels = 1,
                    };
                    var gpu = Sdl(SDL.CreateGPUTexture(_device.Handle, in info), "SDL_CreateGPUTexture(imgui)");
                    _ownedTextures.Add(gpu);
                    uploader.UploadTexture(gpu, 0, (uint)tex.Width, (uint)tex.Height, Premultiplied(tex));
                    tex.SetTexID(new ImTextureID(gpu));
                    tex.SetStatus(ImTextureStatus.Ok);
                    break;
                }
                case ImTextureStatus.WantUpdates:
                {
                    // Re-send the whole texture: the font atlas is small and changes rarely.
                    var gpu = (nint)(ulong)tex.GetTexID().Handle;
                    uploader.UploadTexture(gpu, 0, (uint)tex.Width, (uint)tex.Height, Premultiplied(tex));
                    tex.SetStatus(ImTextureStatus.Ok);
                    break;
                }
                case ImTextureStatus.WantDestroy when tex.UnusedFrames > 0:
                {
                    var gpu = (nint)(ulong)tex.GetTexID().Handle;
                    if (_ownedTextures.Remove(gpu)) SDL.ReleaseGPUTexture(_device.Handle, gpu); // SDL defers the release until the GPU is done
                    tex.SetTexID(new ImTextureID(0ul));
                    tex.SetStatus(ImTextureStatus.Destroyed);
                    break;
                }
            }
        }
    }

    // The pipeline blends premultiplied colour, like the engine's own textures; ImGui's are straight alpha.
    private ReadOnlySpan<byte> Premultiplied(ImTextureDataPtr tex)
    {
        var n = tex.Width * tex.Height * 4;
        if (_textureScratch.Length < n) _textureScratch = new byte[n];
        var src = new ReadOnlySpan<byte>(tex.GetPixels(), n);
        var dst = _textureScratch.AsSpan(0, n);
        for (var i = 0; i < n; i += 4)
        {
            int a = src[i + 3];
            dst[i] = (byte)((src[i] * a + 127) / 255);
            dst[i + 1] = (byte)((src[i + 1] * a + 127) / 255);
            dst[i + 2] = (byte)((src[i + 2] * a + 127) / 255);
            dst[i + 3] = (byte)a;
        }
        return dst;
    }

    private void EnsureBuffer(ref nint buffer, ref uint capacity, uint bytes, SDL.GPUBufferUsageFlags usage, string name)
    {
        if (buffer != 0 && capacity >= bytes) return;
        if (buffer != 0) SDL.ReleaseGPUBuffer(_device.Handle, buffer);
        capacity = Math.Max(bytes, Math.Max(capacity * 2, 64u * 1024));
        var info = new SDL.GPUBufferCreateInfo { Usage = usage, Size = capacity };
        buffer = Sdl(SDL.CreateGPUBuffer(_device.Handle, in info), $"SDL_CreateGPUBuffer({name})");
    }

    private nint Pipeline(SDL.GPUTextureFormat target)
    {
        if (_pipelines.TryGetValue(target, out var p)) return p;
        var color = new SDL.GPUColorTargetDescription
        {
            Format = target,
            BlendState = new SDL.GPUColorTargetBlendState
            {
                EnableBlend = true,
                // Premultiplied: the shader premultiplies vertex colours and every texture is premultiplied.
                SrcColorBlendFactor = SDL.GPUBlendFactor.One,
                DstColorBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = SDL.GPUBlendOp.Add,
                SrcAlphaBlendFactor = SDL.GPUBlendFactor.One,
                DstAlphaBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
                AlphaBlendOp = SDL.GPUBlendOp.Add,
            },
        };
        var vertexBuffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(ImDrawVert), InputRate = SDL.GPUVertexInputRate.Vertex };
        var attributes = stackalloc SDL.GPUVertexAttribute[3]
        {
            new() { Location = 0, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 0 },
            new() { Location = 1, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 8 },
            new() { Location = 2, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 16 },
        };
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _fragmentShader,
            VertexInputState = new SDL.GPUVertexInputState
            {
                VertexBufferDescriptions = (nint)(&vertexBuffer), NumVertexBuffers = 1,
                VertexAttributes = (nint)attributes, NumVertexAttributes = 3,
            },
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = new SDL.GPURasterizerState { FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.None },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1 },
        };
        p = Sdl(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(imgui)");
        _pipelines[target] = p;
        return p;
    }

    private static nint Sdl(nint result, string what) =>
        result != 0 ? result : throw new InvalidOperationException($"{what} failed: {SDL.GetError()}");

    private static ImGuiKey MapKey(SDL.Keycode key, SDL.Scancode scancode)
    {
        var k = (uint)key;
        if (k is >= 'a' and <= 'z') return ImGuiKey.A + (int)(k - 'a');
        if (k is >= '0' and <= '9') return ImGuiKey.Key0 + (int)(k - '0');
        if (scancode is >= SDL.Scancode.F1 and <= SDL.Scancode.F12) return ImGuiKey.F1 + (scancode - SDL.Scancode.F1);
        if (scancode is >= SDL.Scancode.F13 and <= SDL.Scancode.F24) return ImGuiKey.F13 + (scancode - SDL.Scancode.F13);
        return scancode switch
        {
            SDL.Scancode.Tab => ImGuiKey.Tab,
            SDL.Scancode.Left => ImGuiKey.LeftArrow,
            SDL.Scancode.Right => ImGuiKey.RightArrow,
            SDL.Scancode.Up => ImGuiKey.UpArrow,
            SDL.Scancode.Down => ImGuiKey.DownArrow,
            SDL.Scancode.Pageup => ImGuiKey.PageUp,
            SDL.Scancode.Pagedown => ImGuiKey.PageDown,
            SDL.Scancode.Home => ImGuiKey.Home,
            SDL.Scancode.End => ImGuiKey.End,
            SDL.Scancode.Insert => ImGuiKey.Insert,
            SDL.Scancode.Delete => ImGuiKey.Delete,
            SDL.Scancode.Backspace => ImGuiKey.Backspace,
            SDL.Scancode.Space => ImGuiKey.Space,
            SDL.Scancode.Return => ImGuiKey.Enter,
            SDL.Scancode.KpEnter => ImGuiKey.KeypadEnter,
            SDL.Scancode.Escape => ImGuiKey.Escape,
            SDL.Scancode.Minus => ImGuiKey.Minus,
            SDL.Scancode.Period => ImGuiKey.Period,
            SDL.Scancode.Comma => ImGuiKey.Comma,
            SDL.Scancode.Apostrophe => ImGuiKey.Apostrophe,
            SDL.Scancode.Slash => ImGuiKey.Slash,
            SDL.Scancode.Semicolon => ImGuiKey.Semicolon,
            SDL.Scancode.Equals => ImGuiKey.Equal,
            SDL.Scancode.Leftbracket => ImGuiKey.LeftBracket,
            SDL.Scancode.Rightbracket => ImGuiKey.RightBracket,
            SDL.Scancode.Backslash => ImGuiKey.Backslash,
            SDL.Scancode.Grave => ImGuiKey.GraveAccent,
            SDL.Scancode.Capslock => ImGuiKey.CapsLock,
            SDL.Scancode.Scrolllock => ImGuiKey.ScrollLock,
            SDL.Scancode.NumLockClear => ImGuiKey.NumLock,
            SDL.Scancode.Printscreen => ImGuiKey.PrintScreen,
            SDL.Scancode.Pause => ImGuiKey.Pause,
            SDL.Scancode.Kp0 => ImGuiKey.Keypad0,
            SDL.Scancode.Kp1 => ImGuiKey.Keypad1,
            SDL.Scancode.Kp2 => ImGuiKey.Keypad2,
            SDL.Scancode.Kp3 => ImGuiKey.Keypad3,
            SDL.Scancode.Kp4 => ImGuiKey.Keypad4,
            SDL.Scancode.Kp5 => ImGuiKey.Keypad5,
            SDL.Scancode.Kp6 => ImGuiKey.Keypad6,
            SDL.Scancode.Kp7 => ImGuiKey.Keypad7,
            SDL.Scancode.Kp8 => ImGuiKey.Keypad8,
            SDL.Scancode.Kp9 => ImGuiKey.Keypad9,
            SDL.Scancode.KpPeriod => ImGuiKey.KeypadDecimal,
            SDL.Scancode.KpDivide => ImGuiKey.KeypadDivide,
            SDL.Scancode.KpMultiply => ImGuiKey.KeypadMultiply,
            SDL.Scancode.KpMinus => ImGuiKey.KeypadSubtract,
            SDL.Scancode.KpPlus => ImGuiKey.KeypadAdd,
            SDL.Scancode.KpEquals => ImGuiKey.KeypadEqual,
            SDL.Scancode.LGUI => ImGuiKey.LeftSuper,
            SDL.Scancode.RGUI => ImGuiKey.RightSuper,
            SDL.Scancode.Application => ImGuiKey.Menu,
            SDL.Scancode.LCtrl => ImGuiKey.LeftCtrl,
            SDL.Scancode.RCtrl => ImGuiKey.RightCtrl,
            SDL.Scancode.LShift => ImGuiKey.LeftShift,
            SDL.Scancode.RShift => ImGuiKey.RightShift,
            SDL.Scancode.LAlt => ImGuiKey.LeftAlt,
            SDL.Scancode.RAlt => ImGuiKey.RightAlt,
            _ => ImGuiKey.None,
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        foreach (var t in _ownedTextures) SDL.ReleaseGPUTexture(_device.Handle, t);
        _ownedTextures.Clear();
        if (_vertexBuffer != 0) SDL.ReleaseGPUBuffer(_device.Handle, _vertexBuffer);
        if (_indexBuffer != 0) SDL.ReleaseGPUBuffer(_device.Handle, _indexBuffer);
        if (_sampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _sampler);
        if (_nearestSampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _nearestSampler);
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
        _vertexBuffer = _indexBuffer = _sampler = _nearestSampler = _vertexShader = _fragmentShader = 0;
        if (_textInput) { SDL.StopTextInput(_window); _textInput = false; }
        if (!_context.IsNull)
        {
            ImGui.SetCurrentContext(_context);
            ImGui.DestroyContext(_context);
        }
    }
}
