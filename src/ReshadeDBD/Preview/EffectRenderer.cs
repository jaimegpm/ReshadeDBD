using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

namespace ReshadeDBD.Preview;

internal sealed class EffectRenderer : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool Create(uint api, nint device, nint context, nint chain, [MarshalAs(UnmanagedType.LPUTF8Str)] string config, out nint runtime);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RuntimeAction(nint runtime);
    private readonly string session;
    private readonly GameInstallation game;
    private readonly ID3D11Device device;
    private readonly ID3D11DeviceContext context;
    private readonly IDXGISwapChain1 chain;
    private readonly ID3D11Texture2D buffer;
    private readonly Create create;
    private readonly RuntimeAction destroy;
    private readonly RuntimeAction render;
    private ID3D11Texture2D? photo;
    private nint runtime;
    private int sequence;
    public const int Width = 1920, Height = 1080;

    public EffectRenderer(nint window, GameInstallation installation, string folder)
    {
        game = installation;
        session = folder;
        Directory.CreateDirectory(session);
        File.WriteAllText(Path.Combine(session, "ReShade.ini"), "[INSTALL]\nLogging=1\n");
        var library = Path.Combine(session, "ReShade64.dll");
        File.Copy(game.Runtime!, library);
        Environment.SetEnvironmentVariable("RESHADE_BASE_PATH_OVERRIDE", session);
        Environment.SetEnvironmentVariable("RESHADE_DISABLE_GRAPHICS_HOOK", "1");
        Environment.SetEnvironmentVariable("RESHADE_DISABLE_INPUT_HOOK", "1");
        Environment.SetEnvironmentVariable("RESHADE_DISABLE_NETWORK_HOOK", "1");
        // This viewer owns the swap chain and calls the official effect runtime explicitly.
        D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out device, out context).CheckError();
        using var factory = CreateDXGIFactory1<IDXGIFactory2>();
        var desc = new SwapChainDescription1
        {
            Width = Width,
            Height = Height,
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new(1, 0),
            SwapEffect = SwapEffect.FlipDiscard,
            Scaling = Scaling.Stretch
        };
        chain = factory.CreateSwapChainForHwnd(device, window, desc);
        factory.MakeWindowAssociation(window, WindowAssociationFlags.IgnoreAltEnter);
        buffer = chain.GetBuffer<ID3D11Texture2D>(0);
        var module = NativeLibrary.Load(library);
        create = GetRuntimeFunction<Create>(module, "ReShadeCreateEffectRuntime");
        destroy = GetRuntimeFunction<RuntimeAction>(module, "ReShadeDestroyEffectRuntime");
        render = GetRuntimeFunction<RuntimeAction>(module, "ReShadeUpdateAndPresentEffectRuntime");
    }

    private static T GetRuntimeFunction<T>(nint module, string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(module, name, out var function))
            throw new InvalidOperationException("This ReShade version cannot run a separate preview. Open Settings, choose Installation and use the official ReShade installer to update it.");
        return Marshal.GetDelegateForFunctionPointer<T>(function);
    }

    public void SetPhoto(string path)
    {
        using var source = Image.FromFile(path);
        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.DrawImage(source, new Rectangle(0, 0, Width, Height));
        var bits = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var desc = new Texture2DDescription
            {
                Width = Width,
                Height = Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new(1, 0),
                Usage = ResourceUsage.Immutable,
                BindFlags = BindFlags.ShaderResource
            };
            using var old = photo;
            photo = device.CreateTexture2D(desc, new[] { new SubresourceData(bits.Scan0, (uint)bits.Stride) });
        }
        finally { bitmap.UnlockBits(bits); }
    }

    public void SetPreset(Preset preset)
    {
        if (runtime != 0)
        {
            destroy(runtime);
            runtime = 0;
        }
        var dir = Path.Combine(session, (++sequence).ToString());
        Directory.CreateDirectory(dir);
        var work = Path.Combine(dir, "Preview.ini");
        File.Copy(preset.FilePath, work);
        var config = Path.Combine(dir, "ReShade.ini");
        var source = new ReShadeInstallation(game);
        static string Paths(string[] paths) => string.Join(',', paths.Select(p => p.Replace(",", ",,")));
        var gameConfig = IniSettings.Section(game.Config, "GENERAL");
        var cache = Path.Combine(Directory.GetParent(session)!.FullName, "Shader cache");
        Directory.CreateDirectory(cache);
        File.WriteAllLines(config, ["[GENERAL]", "PresetPath=" + work.Replace(",", ",,"), "EffectSearchPaths=" + Paths(source.SearchPaths(true)),
            "TextureSearchPaths=" + Paths(source.SearchPaths(false)), "PerformanceMode=1", "SkipLoadingDisabledEffects=1", "PresetTransitionDuration=0",
            "IntermediateCachePath=" + cache, "PreprocessorDefinitions=" + gameConfig.GetValueOrDefault("PreprocessorDefinitions", ""),
            "[OVERLAY]", "TutorialProgress=4", "ShowFPS=0", "ShowClock=0", "NoFontScaling=1", "[INPUT]", "KeyOverlay=0,0,0,0"]);
        if (!create(0xb000, device.NativePointer, context.NativePointer, chain.NativePointer, config, out runtime))
            throw new InvalidOperationException("ReShade could not create the Direct3D 11 preview. Check the installed runtime and effects.");
    }

    public void Frame(bool effects)
    {
        if (photo == null)
            return;
        context.CopyResource(buffer, photo);
        if (effects && runtime != 0)
            render(runtime);
        chain.Present(1, PresentFlags.None).CheckError();
    }

    internal Bitmap Capture(bool effects)
    {
        context.CopyResource(buffer, photo!);
        if (effects) render(runtime);
        var desc = buffer.Description;
        desc.Usage = ResourceUsage.Staging;
        desc.BindFlags = BindFlags.None;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        desc.MiscFlags = ResourceOptionFlags.None;
        using var copy = device.CreateTexture2D(desc);
        context.CopyResource(copy, buffer);
        context.Map(copy, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None, out var data).CheckError();
        try
        {
            using var mapped = new Bitmap(Width, Height, checked((int)data.RowPitch), PixelFormat.Format32bppRgb, data.DataPointer);
            return mapped.Clone(new Rectangle(0, 0, Width, Height), PixelFormat.Format24bppRgb);
        }
        finally { context.Unmap(copy, 0); }
    }

    public void Dispose()
    {
        if (runtime != 0)
        {
            destroy(runtime);
            runtime = 0;
        }
        photo?.Dispose();
        buffer.Dispose();
        chain.Dispose();
        context.Dispose();
        device.Dispose();
    }
}
