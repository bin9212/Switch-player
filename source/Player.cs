using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Serialization;
using DirectShowLib;

public class Preferences {
    public int X = -1, Y = -1, Width = 1920, Height = 1080, Volume = 80, GpuMode = 0;
    public bool Muted = false, AlwaysOnTop = false;
}

public class Player : Form {
    static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SwitchPlayer");
    static string SettingsPath = Path.Combine(DataDir, "settings.xml");
    Preferences prefs = new Preferences();
    IFilterGraph2 graph; ICaptureGraphBuilder2 builder; IBaseFilter video, audio, renderer;
    GpuDisplay gpuDisplay;ToolStripMenuItem gpuOffItem,gpuOnItem;
    IVMRWindowlessControl9 display; IMediaControl control; IBasicAudio volume;
    Timer retry = new Timer(), osdTimer = new Timer(), saveTimer = new Timer(); bool fullscreen, closing, connecting; Rectangle windowBounds;
    IVMRMixerBitmap9 mixer; string osdText = ""; Timer statsTimer=new Timer(); int statsSamples, lastDrawn; DateTime lastStatsTime;
    Font messageFont = new Font("맑은 고딕",12);
    // Frame watchdog: capture can stop delivering frames without a DeviceLost event (e.g. dock re-plug).
    int watchDrawn=-1, stallTicks, stallLimit=2; string lastError="", lastFormats="";
    static XmlSerializer serializer = new XmlSerializer(typeof(Preferences));
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    string status = "HD60 X에 연결하는 중…";
    ToolStripMenuItem muteItem, topItem;
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    [STAThread] public static void Main() {
        // Let the renderer draw directly at physical display resolution instead of Windows bitmap-stretching a 96-DPI window.
        try {if(!SetProcessDpiAwarenessContext((IntPtr)(-4)))SetProcessDPIAware();}catch(EntryPointNotFoundException){SetProcessDPIAware();}
        bool created;
        using(var single = new System.Threading.Mutex(true, "Local\\SwitchPlayer.HD60X", out created)) {
            if(!created) { MessageBox.Show("스위치 플레이어가 이미 실행 중입니다.", "Switch Player"); return; }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Player());
        }
    }
    public Player() {
        Directory.CreateDirectory(DataDir);
        try { using(var f = File.OpenRead(SettingsPath)) prefs = (Preferences)serializer.Deserialize(f); } catch { }
        prefs.Volume=Math.Max(0,Math.Min(100,prefs.Volume));
        if(prefs.GpuMode!=2)prefs.GpuMode=0;
        if(!((prefs.Width==1920&&prefs.Height==1080)||(prefs.Width==2560&&prefs.Height==1440)||(prefs.Width==3840&&prefs.Height==2160))) {prefs.Width=1920;prefs.Height=1080;}
        Text = "Switch Player"; BackColor = Color.Black; ForeColor = Color.White;
        try {Icon=new Icon(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SwitchPlayer.ico"));}catch{}
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None; MinimumSize = new Size(320,180);
        Size = new Size(Math.Max(320, prefs.Width), Math.Max(180, prefs.Height));
        StartPosition = FormStartPosition.CenterScreen;
        Rectangle saved = new Rectangle(prefs.X,prefs.Y,Width,Height);
        if(prefs.X != -1 && Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea,saved).Width >= 100 && Rectangle.Intersect(s.WorkingArea,saved).Height >= 100)) {
            StartPosition = FormStartPosition.Manual; Location = saved.Location;
        }
        TopMost = prefs.AlwaysOnTop; KeyPreview = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("전체화면 / 창 모드    더블클릭 · F11", null, (s,e)=>ToggleFullscreen());
        menu.Items.Add("원본 크기 1920 × 1080 (1:1)    F8", null, (s,e)=>SetSize(1920,1080));
        menu.Items.Add("창 크기 2560 × 1440 (16:9)", null, (s,e)=>SetSize(2560,1440));
        menu.Items.Add("창 크기 3840 × 2160 (16:9)", null, (s,e)=>SetSize(3840,2160));
        var gpuMenu=new ToolStripMenuItem("NVIDIA GPU 업스케일링");
        gpuOffItem=new ToolStripMenuItem("끄기 · Lanczos 확대    F6",null,(s,e)=>SetGpuMode(0));gpuOnItem=new ToolStripMenuItem("켜기 · RTX VSR    F6",null,(s,e)=>SetGpuMode(2));
        gpuMenu.DropDownItems.Add(gpuOffItem);gpuMenu.DropDownItems.Add(gpuOnItem);menu.Items.Add(gpuMenu);
        gpuOffItem.Checked=prefs.GpuMode==0;gpuOnItem.Checked=prefs.GpuMode==2;
        menu.Items.Add("GPU 처리 정보 표시    S",null,(s,e)=>{if(gpuDisplay!=null)gpuDisplay.ToggleStats(prefs.GpuMode);});
        menu.Items.Add(new ToolStripSeparator());
        muteItem = new ToolStripMenuItem("음소거    M", null, (s,e)=>{prefs.Muted=!prefs.Muted; ApplyVolume();}); menu.Items.Add(muteItem);
        topItem = new ToolStripMenuItem("항상 위에    T", null, (s,e)=>{TopMost=!TopMost; prefs.AlwaysOnTop=TopMost; topItem.Checked=TopMost; Save();}); menu.Items.Add(topItem); topItem.Checked=TopMost;
        menu.Items.Add("다시 연결    R", null, (s,e)=>Connect());
        menu.Items.Add("사용법", null, (s,e)=>MessageBox.Show("드래그: 창 이동\n창 크기: 우클릭 메뉴에서 선택 (16:9 고정)\nF6: RTX VSR 켜기/끄기 · S: GPU 처리 정보\n더블클릭 · F11: 전체화면\nEsc: 전체화면 해제 / F8: 원본 크기\nM: 음소거 / ↑ ↓ · 휠: 음량 1%\nT: 항상 위 / R: 다시 연결\nAlt+F4: 종료\n\nHD60 X · 1920×1080 · 60fps\n창 위치, 크기, 음량, RTX VSR 선택은 자동 저장됩니다.",Text));
        menu.Items.Add("종료    Alt+F4", null, (s,e)=>Close()); ContextMenuStrip=menu;
        MouseDoubleClick += (s,e)=>{if(e.Button==MouseButtons.Left) ToggleFullscreen();};
        MouseDown += (s,e)=>{if(e.Button==MouseButtons.Left && e.Clicks==1 && !fullscreen) { ReleaseCapture(); SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero); }};
        MouseWheel += (s,e)=>{if(e.Delta!=0)ChangeVolume(e.Delta>0?1:-1);};
        KeyDown += (s,e)=>{
            if(e.KeyCode==Keys.F11 || (e.Alt && e.KeyCode==Keys.Enter)) ToggleFullscreen();
            else if(e.KeyCode==Keys.Escape && fullscreen) ToggleFullscreen();
            else if(e.KeyCode==Keys.M) {prefs.Muted=!prefs.Muted;ApplyVolume();}
            else if(e.KeyCode==Keys.Up) ChangeVolume(1);
            else if(e.KeyCode==Keys.Down) ChangeVolume(-1);
            else if(e.KeyCode==Keys.F8) SetSize(1920,1080);
            else if(e.KeyCode==Keys.F6) SetGpuMode(prefs.GpuMode==2?0:2);
            else if(e.KeyCode==Keys.S && gpuDisplay!=null) gpuDisplay.ToggleStats(prefs.GpuMode);
            else if(e.KeyCode==Keys.R) Connect();
            else if(e.KeyCode==Keys.T) {topItem.PerformClick();}
        };
        osdTimer.Interval=1400;osdTimer.Tick+=(s,e)=>{osdTimer.Stop();osdText="";DrawVolume();};
        saveTimer.Interval=500;saveTimer.Tick+=(s,e)=>{saveTimer.Stop();Save();};
        statsTimer.Interval=10000;statsTimer.Tick+=(s,e)=>{LogStats();if(++statsSamples>=3)statsTimer.Stop();};
        Resize += (s,e)=>{PositionVideo();if(osdText!="")DrawVolume();Invalidate();};
        retry.Interval=3000; retry.Tick += (s,e)=>{
            if(graph==null) {Connect(); return;}
            var events=graph as IMediaEventEx; EventCode code; IntPtr a,b;
            while(events!=null && events.GetEvent(out code,out a,out b,0)==0) {
                events.FreeEventParams(code,a,b);
                if(code==EventCode.DeviceLost || code==EventCode.ErrorAbort) { Disconnect();status="연결이 끊겼습니다. 다시 연결하는 중…";Invalidate(); break; }
            }
            CheckFrames();
        };
        Shown += (s,e)=>{BeginInvoke((Action)Connect);retry.Start();};
        FormClosing += (s,e)=>{closing=true;retry.Stop();osdTimer.Stop();saveTimer.Stop();statsTimer.Stop();Save();Disconnect();messageFont.Dispose();};
    }
    void Log(string s) {try {File.AppendAllText(Path.Combine(DataDir,"player.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);}catch{}}
    // Called every 3 s. No new frames for 6 s -> reconnect. If that does not help (e.g. Switch asleep),
    // wait twice as long each time, up to 60 s, so a missing signal does not cause constant reconnects.
    void CheckFrames() {
        var q=renderer as IQualProp;int drawn;
        if(graph==null || connecting || q==null || WindowState==FormWindowState.Minimized || q.get_FramesDrawn(out drawn)<0)return;
        if(drawn!=watchDrawn) {watchDrawn=drawn;stallTicks=0;if(drawn>0)stallLimit=2;return;}
        if(++stallTicks<stallLimit)return;
        Log("No new frames for "+(stallTicks*3)+"s; reconnecting");
        stallLimit=Math.Min(stallLimit*2,20);status="영상이 멈췄습니다. 다시 연결하는 중…";Connect();
    }
    void LogStats() {var q=renderer as IQualProp;if(q==null)return;int dropped,drawn;q.get_FramesDroppedInRenderer(out dropped);q.get_FramesDrawn(out drawn);var now=DateTime.UtcNow;double current=(drawn-lastDrawn)/Math.Max(0.001,(now-lastStatsTime).TotalSeconds);Log("Renderer: "+current.ToString("F2")+"fps (interval); drawn="+drawn+"; dropped="+dropped);lastDrawn=drawn;lastStatsTime=now;}
    void SetSize(int w,int h) {if(fullscreen)ToggleFullscreen(); Size=new Size(w,h);var screen=Screen.FromControl(this);Location=new Point(screen.Bounds.X+(screen.Bounds.Width-w)/2,screen.Bounds.Y+(screen.Bounds.Height-h)/2);Save();}
    void SetGpuMode(int mode) {
        if(prefs.GpuMode==mode)return;prefs.GpuMode=mode;
        gpuOffItem.Checked=mode==0;gpuOnItem.Checked=mode==2;Save();
        try {
            if(gpuDisplay!=null)gpuDisplay.Apply(mode);else Connect();
            Log("NVIDIA GPU mode: "+mode);
        }
        catch(Exception ex){Log(ex.ToString());MessageBox.Show(ex.Message,Text);}
        osdText=mode==2?"RTX VSR  켜기":"RTX VSR  끄기";DrawVolume();osdTimer.Stop();osdTimer.Start();
        statsSamples=0;lastDrawn=0;var quality=renderer as IQualProp;if(quality!=null)quality.get_FramesDrawn(out lastDrawn);lastStatsTime=DateTime.UtcNow;statsTimer.Stop();statsTimer.Start();
    }
    void ToggleFullscreen() {
        if(!fullscreen) {windowBounds=Bounds;fullscreen=true;Bounds=Screen.FromControl(this).Bounds;}
        else {fullscreen=false;Bounds=windowBounds;Save();} PositionVideo();
    }
    void Save() {
        Rectangle r=fullscreen?windowBounds:Bounds;
        prefs.X=r.X;prefs.Y=r.Y;prefs.Width=r.Width;prefs.Height=r.Height;
        try {using(var f=File.Create(SettingsPath))serializer.Serialize(f,prefs);}catch{}
    }
    void ChangeVolume(int d) {prefs.Volume=Math.Max(0,Math.Min(100,prefs.Volume+d));prefs.Muted=false;ApplyVolume();}
    void ApplyVolume() {ApplyVolume(true);}
    void ApplyVolume(bool show) {
        muteItem.Checked=prefs.Muted;
        muteItem.Text="음소거    M   ·   현재 "+prefs.Volume+"%";
        if(volume!=null) volume.put_Volume(prefs.Muted||prefs.Volume==0?-10000:(int)(2000*Math.Log10(prefs.Volume/100.0)));
        saveTimer.Stop();saveTimer.Start();
        if(show) {osdText=prefs.Muted?"음소거":"음량  "+prefs.Volume+"%";DrawVolume();osdTimer.Stop();osdTimer.Start();}
    }
    void DrawVolume() {
        if(gpuDisplay!=null && osdText==""){gpuDisplay.HideBitmap();return;}
        if(mixer==null && gpuDisplay==null) {Invalidate();return;}
        if(osdText=="") {var off=new VMR9AlphaBitmap();off.dwFlags=VMR9AlphaBitmapFlags.Disable;int hr=mixer.SetAlphaBitmap(ref off);if(hr<0)Log("OSD hide: "+hr.ToString("X"));return;}
        using(var bmp=new Bitmap(240,64,System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
            using(var g=Graphics.FromImage(bmp)) {
                g.Clear(Color.FromArgb(24,27,32));
                using(var font=new Font("맑은 고딕",18,FontStyle.Bold))
                    TextRenderer.DrawText(g,osdText,font,new Rectangle(0,0,240,50),Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                g.FillRectangle(Brushes.DimGray,16,53,208,4);
                using(var brush=new SolidBrush(prefs.Muted?Color.Gray:Color.FromArgb(70,210,165)))g.FillRectangle(brush,16,53,208*(prefs.Muted?0:prefs.Volume)/100,4);
            }
            // MPCVR's MF bitmap upload uses the opposite DIB row order from the VMR9 path.
            if(gpuDisplay!=null)bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);
            IntPtr dc=CreateCompatibleDC(IntPtr.Zero), hb=bmp.GetHbitmap(), old=SelectObject(dc,hb);
            try {
                var overlay=new VMR9AlphaBitmap();overlay.dwFlags=VMR9AlphaBitmapFlags.hDC;overlay.hdc=dc;
                overlay.rSrc=new DsRect(0,0,240,64);overlay.rDest=new NormalizedRect();
                // Normalized video coordinates preserve the HUD shape even when the window is resized.
                float w=Math.Min(0.5f,240f/Math.Max(320,ClientSize.Width));
                overlay.rDest.left=0.025f;overlay.rDest.top=0.04f;overlay.rDest.right=0.025f+w;overlay.rDest.bottom=0.04f+w*(64f/240)*(1920f/1080);
                overlay.fAlpha=0.94f;int hr=gpuDisplay!=null?gpuDisplay.DrawBitmap(dc,overlay.rDest):mixer.SetAlphaBitmap(ref overlay);if(hr<0)Log("OSD draw: "+hr.ToString("X"));
            } finally {SelectObject(dc,old);DeleteObject(hb);DeleteDC(dc);}
        }
    }
    static void Check(int hr) {DsError.ThrowExceptionForHR(hr);}
    static IBaseFilter Bind(Guid category, string match) {
        var devices=DsDevice.GetDevicesOfCat(category);
        try {
            var dev=devices.FirstOrDefault(d=>d.Name.IndexOf(match,StringComparison.OrdinalIgnoreCase)>=0);
            if(dev==null) throw new Exception(match+" 장치를 찾을 수 없습니다.");
            object filter; var iid=typeof(IBaseFilter).GUID; dev.Mon.BindToObject(null,null,ref iid,out filter); return (IBaseFilter)filter;
        } finally {foreach(var dev in devices) dev.Dispose();}
    }
    void ConfigureVideo() {
        object obj;
        Check(builder.FindInterface(PinCategory.Capture,MediaType.Video,video,typeof(IAMStreamConfig).GUID,out obj));
        var config=(IAMStreamConfig)obj; int count,size; Check(config.GetNumberOfCapabilities(out count,out size));
        IntPtr caps=Marshal.AllocCoTaskMem(size); bool chosen=false;
        try {
            LogFormats(config,count,caps);
            // YUY2 (4:2:2) only: HD60 X has no RGB, and NV12 (4:2:0) halves vertical colour resolution.
            for(int i=0;i<count && !chosen;i++) {
                AMMediaType mt; Check(config.GetStreamCaps(i,out mt,caps));
                try {
                    if(mt.formatType!=FormatType.VideoInfo) continue;
                    var vi=(VideoInfoHeader)Marshal.PtrToStructure(mt.formatPtr,typeof(VideoInfoHeader));
                    if(vi.BmiHeader.Width==1920 && Math.Abs(vi.BmiHeader.Height)==1080 && mt.subType==MediaSubType.YUY2) {
                        vi.AvgTimePerFrame=166667; Marshal.StructureToPtr(vi,mt.formatPtr,false);
                        if(config.SetFormat(mt)<0)continue;chosen=true;Log("Input format: 1920x1080 YUY2 60fps");
                    }
                } finally {DsUtils.FreeAMMediaType(mt);}
            }
            if(!chosen) throw new Exception("1080p60 입력 형식을 찾지 못했습니다.");
        } finally {Marshal.FreeCoTaskMem(caps);Marshal.ReleaseComObject(config);}
    }
    static string SubtypeName(Guid g) {
        if(g==MediaSubType.RGB24)return "RGB24";if(g==MediaSubType.RGB32)return "RGB32";if(g==MediaSubType.ARGB32)return "ARGB32";
        byte[] b=g.ToByteArray();var t=System.Text.Encoding.ASCII.GetString(b,0,4);
        return t.All(c=>c>=32&&c<127)?t:g.ToString();
    }
    void LogFormats(IAMStreamConfig config,int count,IntPtr caps) {
        var lines=new System.Collections.Generic.List<string>();
        for(int i=0;i<count;i++) {
            AMMediaType mt;if(config.GetStreamCaps(i,out mt,caps)<0)continue;
            try {
                if(mt.formatType!=FormatType.VideoInfo&&mt.formatType!=FormatType.VideoInfo2)continue;
                int w,h;long frame;
                if(mt.formatType==FormatType.VideoInfo){var v=(VideoInfoHeader)Marshal.PtrToStructure(mt.formatPtr,typeof(VideoInfoHeader));w=v.BmiHeader.Width;h=Math.Abs(v.BmiHeader.Height);frame=v.AvgTimePerFrame;}
                else {var v=(VideoInfoHeader2)Marshal.PtrToStructure(mt.formatPtr,typeof(VideoInfoHeader2));w=v.BmiHeader.Width;h=Math.Abs(v.BmiHeader.Height);frame=v.AvgTimePerFrame;}
                lines.Add(SubtypeName(mt.subType)+" "+w+"x"+h+" "+(frame>0?(10000000.0/frame).ToString("F2"):"?")+"fps"+(mt.formatType==FormatType.VideoInfo2?" (VIH2)":""));
            } finally {DsUtils.FreeAMMediaType(mt);}
        }
        var text=string.Join(Environment.NewLine,lines.Distinct());
        if(text==lastFormats)return; // unchanged since last connect: skip the 32-line log and file rewrite
        lastFormats=text;Log("Capture formats:"+Environment.NewLine+text);
        try {File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"capture-formats.txt"),"HD60 X가 보내는 영상 형식 ("+DateTime.Now.ToString("s")+")"+Environment.NewLine+text+Environment.NewLine);}catch{}
    }
    void Connect() {
        if(connecting || closing)return; connecting=true;Disconnect();
        try {
            graph=(IFilterGraph2)new FilterGraph(); builder=(ICaptureGraphBuilder2)new CaptureGraphBuilder2();Check(builder.SetFiltergraph(graph));
            video=Bind(FilterCategory.VideoInputDevice,"Elgato HD60 X");Check(graph.AddFilter(video,"HD60 X Video"));ConfigureVideo();
            // One renderer for both modes: F6 switches RTX VSR without reconnecting, and VSR-off uses Lanczos3 scaling.
            try {
                gpuDisplay=new GpuDisplay(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MpcVideoRenderer64.ax"),Handle,prefs.GpuMode);
                renderer=gpuDisplay.Filter;Check(graph.AddFilter(renderer,"GPU Display"));
                Log("D3D11 renderer loaded; RTX VSR "+(prefs.GpuMode==2?"requested":"off (Lanczos3)"));
            } catch(Exception ex) {
                Log("GPU renderer unavailable, using VMR9: "+ex.Message);
                if(gpuDisplay!=null)try{gpuDisplay.Detach();}catch{}
                gpuDisplay=null;renderer=null;
            }
            if(gpuDisplay==null) {
            Log("Creating renderer");renderer=(IBaseFilter)new VideoMixingRenderer9();Check(graph.AddFilter(renderer,"Switch Display"));
            Check(((IVMRFilterConfig9)renderer).SetNumberOfStreams(1));
            Check(((IVMRFilterConfig9)renderer).SetRenderingMode(VMR9Mode.Windowless));
            display=(IVMRWindowlessControl9)renderer;Check(display.SetVideoClippingWindow(Handle));
            Check(display.SetAspectRatioMode(VMR9AspectRatioMode.LetterBox));
            }
            // This app only displays video. Render the capture pin directly instead of adding a Smart Tee preview branch.
            Log("Rendering video (direct capture pin)");Check(builder.RenderStream(PinCategory.Capture,MediaType.Video,video,null,renderer));
            mixer=renderer as IVMRMixerBitmap9;
            Log("Rendering audio");audio=Bind(FilterCategory.AudioInputDevice,"Elgato HD60 X");Check(graph.AddFilter(audio,"HD60 X Audio"));
            Check(builder.RenderStream(PinCategory.Capture,MediaType.Audio,audio,null,null));
            Log("Starting graph");control=(IMediaControl)graph; volume=graph as IBasicAudio; ApplyVolume(false);PositionVideo();Check(control.Run());
            status="";lastError="";watchDrawn=-1;stallTicks=0;Log("Video and audio graph running.");statsSamples=0;lastDrawn=0;lastStatsTime=DateTime.UtcNow;statsTimer.Stop();statsTimer.Start();Invalidate();
        } catch(Exception ex) {
            // Retries run every 3 s while the device is missing: log each distinct error once, not every retry.
            if(ex.Message!=lastError){Log(ex.ToString());lastError=ex.Message;}
            Disconnect(); status="HD60 X 연결 대기\n\n"+ex.Message+"\n\n다른 프로그램이 장치를 사용 중이면 해제해 주세요.\n3초마다 자동 재시도 · 우클릭: 메뉴";Invalidate();}
        finally {connecting=false;}
    }
    void Disconnect() {
        statsTimer.Stop();
        if(control!=null)try{control.Stop();}catch{}
        if(gpuDisplay!=null)try{gpuDisplay.Detach();}catch{}gpuDisplay=null;
        display=null;control=null;volume=null;mixer=null;
        object[] objects={builder,renderer,audio,video,graph}; builder=null;renderer=null;audio=null;video=null;graph=null;
        foreach(var o in objects) if(o!=null && Marshal.IsComObject(o))try{Marshal.ReleaseComObject(o);}catch{}
    }
    void PositionVideo() {if(display!=null && ClientSize.Width>0 && ClientSize.Height>0) display.SetVideoPosition(null,new DsRect(ClientRectangle));if(gpuDisplay!=null)gpuDisplay.Resize(ClientRectangle);}
    protected override void OnPaintBackground(PaintEventArgs e) {
        // The renderer owns the video area. Avoid clearing it to black on every repaint.
        if(display==null && gpuDisplay==null)base.OnPaintBackground(e);
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if(display!=null) {IntPtr dc=e.Graphics.GetHdc();try{display.RepaintVideo(Handle,dc);}finally{e.Graphics.ReleaseHdc(dc);}}
        if(status!="") TextRenderer.DrawText(e.Graphics,status,messageFont,ClientRectangle,Color.FromArgb(210,215,225),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak);
        if(display==null && gpuDisplay==null && osdText!="")TextRenderer.DrawText(e.Graphics,osdText,messageFont,new Rectangle(16,16,240,64),Color.White,Color.FromArgb(24,27,32),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
    protected override void WndProc(ref Message m) {
        // Reject system resize commands as well as mouse edge resizing. Window movement still works.
        if(m.Msg==0x112 && ((long)m.WParam&0xFFF0)==0xF000) {m.Result=IntPtr.Zero;return;}
        base.WndProc(ref m);
        if(m.Msg==0x84 && (long)m.Result>=10 && (long)m.Result<=17) {
            m.Result=(IntPtr)1;
        }
        if(m.Msg==0x7E && display!=null) display.DisplayModeChanged();
        if(m.Msg==0x02E0 && !fullscreen) {
            var rect=(NativeRect)Marshal.PtrToStructure(m.LParam,typeof(NativeRect));
            Location=new Point(rect.Left,rect.Top);PositionVideo();
        }
        if(m.Msg==0x232 && !fullscreen)Save();
    }
    [StructLayout(LayoutKind.Sequential)] struct NativeRect {public int Left,Top,Right,Bottom;}
}
