using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Rayline
{
    /// Everything that a picture of the figure depends on, in the order of cloud.hlsl.
    [StructLayout(LayoutKind.Sequential)]
    struct Uniforms
    {
        public float SizeX, SizeY, CentreX, CentreY, LimitX, LimitY, None1, None2;
        public float EyeX, EyeY, EyeZ, EyeW;
        public float Unit, Bloom, Busy, On, Bad, Turn, Wave, Sweep, Fade, Loose, Flash, Rush, Tilt, Roll, Thick;
        public int Threads, Pieces, Dust, Pad1, Pad2;
        public float Hub, Hover, Press, Bright;
        public float SignA, SignB, SignMix, Progress;
        public float Spin, There, SpinAt, Pad3;
    }

    /// Draws with Direct3D 11 straight to the screen. Windows lays the picture over the window by itself
    /// (DirectComposition), as light that is added to what is there. So no picture goes through the
    /// processor or waits for WPF, and there are as many of them as the monitor can show.
    ///
    /// All of it belongs to one thread, the one of `Cloud`.
    sealed class Painter : IDisposable
    {
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, int[] levels, int count,
            uint sdk, out IntPtr device, out int level, out IntPtr context);
        [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
        static extern int D3DCompile(byte[] source, IntPtr size, string name, IntPtr defines, IntPtr include, string entry,
            string target, uint flags, uint effects, out IntPtr code, out IntPtr errors);
        [DllImport("dcomp.dll")] static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid id, out IntPtr device);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        // The methods stand in the table of each object, by their place in the headers of Windows.
        delegate int Create3(IntPtr me, IntPtr a, IntPtr b, out IntPtr c);
        delegate int Create4(IntPtr me, IntPtr a, IntPtr b, IntPtr c, out IntPtr d);
        delegate int CreateShader(IntPtr me, IntPtr code, IntPtr size, IntPtr linkage, out IntPtr shader);
        delegate int Create2(IntPtr me, IntPtr a, out IntPtr b);
        delegate int Create1(IntPtr me, out IntPtr a);
        delegate int Parent(IntPtr me, ref Guid id, out IntPtr a);
        delegate int Buffer(IntPtr me, uint number, ref Guid id, out IntPtr a);
        delegate int Target(IntPtr me, IntPtr window, int topmost, out IntPtr a);
        delegate int Set(IntPtr me, IntPtr a);
        delegate int Plain(IntPtr me);
        delegate int Number(IntPtr me, uint a);
        delegate int Show2(IntPtr me, uint interval, uint flags);
        delegate int Resize(IntPtr me, uint count, uint width, uint height, int format, uint flags);
        delegate IntPtr Get(IntPtr me);
        delegate void SetBuffers(IntPtr me, uint slot, uint count, ref IntPtr buffer);
        delegate void SetShader(IntPtr me, IntPtr shader, IntPtr classes, uint count);
        delegate void Draw2(IntPtr me, uint count, uint first);
        delegate void Draw4(IntPtr me, uint count, uint instances, uint first, uint firstInstance);
        delegate void Set1(IntPtr me, IntPtr value);
        delegate void SetKind(IntPtr me, int kind);
        delegate void SetTargets(IntPtr me, uint count, ref IntPtr target, IntPtr depth);
        delegate void SetBlend(IntPtr me, IntPtr state, IntPtr factor, uint mask);
        delegate void SetView(IntPtr me, uint count, ref View view);
        delegate void Update(IntPtr me, IntPtr resource, uint sub, IntPtr box, ref Uniforms data, uint row, uint depth);
        [StructLayout(LayoutKind.Sequential)] struct View { public float X, Y, Width, Height, Near, Far; }

        static T Method<T>(IntPtr of, int place) where T : class
        {
            return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(of), place * IntPtr.Size));
        }
        static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }
        static void Drop(ref IntPtr p) { if (p != IntPtr.Zero) Marshal.Release(p); p = IntPtr.Zero; }
        static IntPtr As(IntPtr p, string id)
        {
            var guid = new Guid(id);
            IntPtr other;
            Check(Marshal.QueryInterface(p, ref guid, out other));
            return other;
        }

        IntPtr device, context, constants, add, over, sides, sheet, back, strands, strand, dots, spark, disc, face;
        IntPtr chain, composer, target, visual, view, ready;
        int width, height;
        /// Calculated by the processor, so it should draw less often.
        public bool IsSlow { get; private set; }

        Draw2 draw;
        Draw4 drawMany;
        SetShader vertexShader, pixelShader;
        SetBlend blend;
        Update update;
        SetBuffers vertexBuffers, pixelBuffers;
        SetKind topology;
        SetTargets targets;
        SetView views;
        Set1 raster;
        Show2 present;

        static readonly string[] entries = { "sheet", "back", "strands", "strand", "dots", "spark", "disc", "face" };
        static readonly Lazy<Task<byte[]>[]> code = new Lazy<Task<byte[]>[]>(() =>
        {
            byte[] source;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("cloud.hlsl"))
            using (var m = new MemoryStream()) { s.CopyTo(m); source = m.ToArray(); }
            return entries.Select((entry, i) => Task.Run(() => Compile(source, entry, i % 2 == 0))).ToArray();
        });
        /// To be called as early as possible: this takes longer than to make the window.
        public static void Warm() { var x = code.Value; }

        public Painter(IntPtr window, int w, int h)
        {
            try { Prepare(window, w, h); }
            catch { Dispose(); throw; }
        }
        void Prepare(IntPtr window, int w, int h)
        {
            int level;
            int[] levels = { 0xb000, 0xa100, 0xa000 };
            // D3D11_CREATE_DEVICE_BGRA_SUPPORT. First the graphics card, then WARP, for example in a
            // virtual machine.
            if (D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, levels, 3, 7, out device, out level, out context) < 0)
            {
                IsSlow = true;
                Check(D3D11CreateDevice(IntPtr.Zero, 5, IntPtr.Zero, 0x20, levels, 3, 7, out device, out level, out context));
            }
            var made = new IntPtr[entries.Length];
            for (int i = 0; i < made.Length; i++) made[i] = Shader(code.Value[i].Result, i % 2 == 0);
            (sheet, back, strands, strand, dots, spark, disc, face) = (made[0], made[1], made[2], made[3], made[4], made[5], made[6], made[7]);
            // D3D11_BUFFER_DESC: a constant buffer for the default use.
            constants = Make(3, new[] { Marshal.SizeOf(typeof(Uniforms)), 0, 4, 0, 0, 0 });
            // D3D11_BLEND_DESC: every thread adds its light, and the button covers what is behind it.
            add = Blend(2);
            over = Blend(6);
            // D3D11_RASTERIZER_DESC: both sides, as a thread turns.
            sides = Make1(22, new[] { 3, 1, 0, 0, 0, 0, 1, 0, 0, 0 });

            draw = Method<Draw2>(context, 13);
            drawMany = Method<Draw4>(context, 21);
            vertexShader = Method<SetShader>(context, 11);
            pixelShader = Method<SetShader>(context, 9);
            blend = Method<SetBlend>(context, 35);
            update = Method<Update>(context, 48);
            vertexBuffers = Method<SetBuffers>(context, 7);
            pixelBuffers = Method<SetBuffers>(context, 16);
            topology = Method<SetKind>(context, 24);
            targets = Method<SetTargets>(context, 33);
            raster = Method<Set1>(context, 43);
            views = Method<SetView>(context, 44);

            IntPtr dxgi = As(device, "54ec77fa-1377-44e6-8c32-88fd5f44c84c"), adapter = IntPtr.Zero, factory = IntPtr.Zero, first = IntPtr.Zero;
            try
            {
                Check(Method<Create1>(dxgi, 7)(dxgi, out adapter));
                var id = new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
                Check(Method<Parent>(adapter, 6)(adapter, ref id, out factory));
                // DXGI_SWAP_CHAIN_DESC1: BGRA with its own alpha, two pictures in turn, and a signal when
                // there is room for the next one.
                var d = GCHandle.Alloc(new[] { w, h, 87, 0, 1, 0, 0x20, 2, 0, 3, 1, 64 }, GCHandleType.Pinned);
                try { Check(Method<Create4>(factory, 24)(factory, device, d.AddrOfPinnedObject(), IntPtr.Zero, out first)); }
                finally { d.Free(); }
                chain = As(first, "a8be2ac4-199f-4946-b331-79599fb98de7");
                Check(Method<Number>(chain, 31)(chain, 2));
                ready = Method<Get>(chain, 33)(chain);
                present = Method<Show2>(chain, 8);
                width = w;
                height = h;
                var kind = new Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
                Check(DCompositionCreateDevice(dxgi, ref kind, out composer));
                Check(Method<Target>(composer, 6)(composer, window, 1, out target));
                Check(Method<Create1>(composer, 7)(composer, out visual));
                Check(Method<Set>(visual, 15)(visual, chain));
                Check(Method<Set>(target, 3)(target, visual));
                Check(Method<Plain>(composer, 3)(composer));
            }
            finally { Drop(ref first); Drop(ref factory); Drop(ref adapter); Drop(ref dxgi); }
        }
        IntPtr Blend(int rest)
        {
            var b = new int[2 + 8 * 8];
            for (int i = 0; i < 8; i++) new[] { i == 0 ? 1 : 0, 2, rest, 1, 2, rest, 1, 15 }.CopyTo(b, 2 + 8 * i);
            return Make1(20, b);
        }
        static byte[] Compile(byte[] source, string entry, bool vertex)
        {
            IntPtr code, errors;
            int result = D3DCompile(source, (IntPtr)source.Length, "cloud", IntPtr.Zero, IntPtr.Zero, entry,
                vertex ? "vs_4_0" : "ps_4_0", 0, 0, out code, out errors);
            if (errors != IntPtr.Zero)
            {
                string text = Marshal.PtrToStringAnsi(Method<Get>(errors, 3)(errors));
                Drop(ref errors);
                if (result < 0) throw new InvalidOperationException(entry + ": " + text);
            }
            Check(result);
            var bytes = new byte[(int)Method<Get>(code, 4)(code)];
            Marshal.Copy(Method<Get>(code, 3)(code), bytes, 0, bytes.Length);
            Drop(ref code);
            return bytes;
        }
        IntPtr Shader(byte[] bytes, bool vertex)
        {
            IntPtr shader;
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { Check(Method<CreateShader>(device, vertex ? 12 : 15)(device, pin.AddrOfPinnedObject(), (IntPtr)bytes.Length, IntPtr.Zero, out shader)); }
            finally { pin.Free(); }
            return shader;
        }
        IntPtr Make(int place, int[] description)
        {
            var pin = GCHandle.Alloc(description, GCHandleType.Pinned);
            try { IntPtr made; Check(Method<Create3>(device, place)(device, pin.AddrOfPinnedObject(), IntPtr.Zero, out made)); return made; }
            finally { pin.Free(); }
        }
        IntPtr Make1(int place, int[] description)
        {
            var pin = GCHandle.Alloc(description, GCHandleType.Pinned);
            try { IntPtr made; Check(Method<Create2>(device, place)(device, pin.AddrOfPinnedObject(), out made)); return made; }
            finally { pin.Free(); }
        }
        void Fit(int w, int h)
        {
            if (w != width || h != height)
            {
                Drop(ref view);
                targets(context, 0, ref view, IntPtr.Zero);
                Check(Method<Resize>(chain, 13)(chain, 0, (uint)w, (uint)h, 0, 64));
                width = w;
                height = h;
            }
            if (view != IntPtr.Zero) return;
            var id = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            IntPtr picture;
            Check(Method<Buffer>(chain, 9)(chain, 0, ref id, out picture));
            try { Check(Method<Create3>(device, 9)(device, picture, IntPtr.Zero, out view)); }
            finally { Drop(ref picture); }
        }

        /// Until the screen can take another picture.
        public void Wait() { WaitForSingleObject(ready, 200); }
        /// One picture, to be shown for so many turns of the monitor.
        public void Paint(Uniforms u, int w, int h, int turns)
        {
            Fit(w, h);
            u.SizeX = width;
            u.SizeY = height;
            update(context, constants, 0, IntPtr.Zero, ref u, 0, 0);
            var port = new View { Width = width, Height = height, Far = 1 };
            vertexBuffers(context, 0, 1, ref constants);
            pixelBuffers(context, 0, 1, ref constants);
            topology(context, 5);
            targets(context, 1, ref view, IntPtr.Zero);
            raster(context, sides);
            views(context, 1, ref port);
            blend(context, IntPtr.Zero, IntPtr.Zero, 0xffffffff);
            Use(sheet, back);
            draw(context, 4, 0);
            blend(context, add, IntPtr.Zero, 0xffffffff);
            Use(strands, strand);
            drawMany(context, (uint)(2 * (u.Pieces + 1)), (uint)u.Threads, 0, 0);
            Use(dots, spark);
            drawMany(context, 4, (uint)(u.Threads * (u.Dust + 1)), 0, 0);
            if (u.There > 0.001f)
            {
                blend(context, over, IntPtr.Zero, 0xffffffff);
                Use(disc, face);
                draw(context, 4, 0);
            }
            Check(present(chain, (uint)turns, 0));
        }
        void Use(IntPtr vertex, IntPtr pixel)
        {
            vertexShader(context, vertex, IntPtr.Zero, 0);
            pixelShader(context, pixel, IntPtr.Zero, 0);
        }
        public void Dispose()
        {
            if (ready != IntPtr.Zero) { CloseHandle(ready); ready = IntPtr.Zero; }
            Drop(ref view);
            // The picture goes from the window together with these.
            if (target != IntPtr.Zero && composer != IntPtr.Zero) { Method<Set>(target, 3)(target, IntPtr.Zero); Method<Plain>(composer, 3)(composer); }
            Drop(ref visual); Drop(ref target); Drop(ref composer); Drop(ref chain);
            Drop(ref constants); Drop(ref add); Drop(ref over); Drop(ref sides);
            Drop(ref sheet); Drop(ref back); Drop(ref strands); Drop(ref strand); Drop(ref dots); Drop(ref spark); Drop(ref disc); Drop(ref face);
            Drop(ref context); Drop(ref device);
        }
    }
}
