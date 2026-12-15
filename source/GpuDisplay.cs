// App-local MPC Video Renderer integration. Interface layouts are pinned to MPCVR 0.11.1.2636.
using System;
using System.Runtime.InteropServices;
using System.Drawing;
using DirectShowLib;

[ComImport,Guid("00000001-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface LocalClassFactory {
 [PreserveSig]int CreateInstance(IntPtr outer,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object value);
 [PreserveSig]int LockServer([MarshalAs(UnmanagedType.Bool)]bool value);
}
[ComImport,Guid("1AB00F10-5F55-42AC-B53F-38649F11BE3E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface MpcSettings {
 [PreserveSig]int GetVideoProcessorInfo(IntPtr nativeWstring); // Not invoked: C++ std::wstring ABI.
 [PreserveSig][return:MarshalAs(UnmanagedType.I1)]bool GetActive();
 [PreserveSig]void GetSettings(IntPtr settings);
 [PreserveSig]void SetSettings(IntPtr settings);
 [PreserveSig]int SaveSettings(); // Deliberately never used: do not alter other media players' settings.
}
[ComImport,Guid("37CBDF10-D65E-4E5A-8F37-40E0C8EA1695"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface MpcConfig {
 [PreserveSig]int GetBool([MarshalAs(UnmanagedType.LPStr)]string field,out byte value);
 [PreserveSig]int GetInt([MarshalAs(UnmanagedType.LPStr)]string field,out int value);
 [PreserveSig]int GetInt64([MarshalAs(UnmanagedType.LPStr)]string field,out long value);
}
[StructLayout(LayoutKind.Sequential)]struct BitmapRect {public int Left,Top,Right,Bottom;}
[StructLayout(LayoutKind.Sequential)]struct BitmapDestination {public float Left,Top,Right,Bottom;}
[StructLayout(LayoutKind.Sequential)]struct AlphaParameters {public int Flags,ColorKey;public BitmapRect Source;public BitmapDestination Destination;public float Alpha;public int Filter;}
[StructLayout(LayoutKind.Sequential)]struct AlphaImage {public int FromDC;public IntPtr DC;public AlphaParameters Parameters;}
[ComImport,Guid("814C7B20-0FDB-4EEC-AF8F-F957C8F69EDC"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface MfMixerBitmap {
 [PreserveSig]int SetAlphaBitmap(ref AlphaImage image);
 [PreserveSig]int ClearAlphaBitmap();
 [PreserveSig]int UpdateAlphaBitmapParameters(ref AlphaParameters parameters);
 [PreserveSig]int GetAlphaBitmapParameters(out AlphaParameters parameters);
}
[ComImport,Guid("FA993888-4383-415A-A930-DD472A8CF6F7"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface MfGetService {
 [PreserveSig]int GetService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object value);
}
public sealed class GpuDisplay {
 static IntPtr module;
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi)]static extern IntPtr GetProcAddress(IntPtr module,string name);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int GetClass(ref Guid clsid,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object factory);
 public IBaseFilter Filter;IVideoWindow window;IBasicVideo2 video;MpcSettings settings;MfMixerBitmap bitmap;bool stats;
 public GpuDisplay(string path,IntPtr owner,int mode) {
  if(module==IntPtr.Zero)module=LoadLibraryEx(path,IntPtr.Zero,0x100|0x800);
  if(module==IntPtr.Zero)throw new Exception("GPU 렌더러 로드 실패: "+Marshal.GetLastWin32Error());
  IntPtr address=GetProcAddress(module,"DllGetClassObject");if(address==IntPtr.Zero)throw new Exception("GPU 렌더러 진입점 오류");
  var create=(GetClass)Marshal.GetDelegateForFunctionPointer(address,typeof(GetClass));
  Guid clsid=new Guid("71F080AA-8661-4093-B15E-4F6903E77D0A"),iid=typeof(LocalClassFactory).GUID;object factory;
  DsError.ThrowExceptionForHR(create(ref clsid,ref iid,out factory));
  try {object filter;Guid filterId=typeof(IBaseFilter).GUID;DsError.ThrowExceptionForHR(((LocalClassFactory)factory).CreateInstance(IntPtr.Zero,ref filterId,out filter));Filter=(IBaseFilter)filter;}finally{Marshal.ReleaseComObject(factory);}
  try {
   long version;DsError.ThrowExceptionForHR(((MpcConfig)Filter).GetInt64("version",out version));
   if(version!=((11L<<32)|(1L<<16)|2636L))throw new Exception("GPU 렌더러 버전 불일치");
   settings=(MpcSettings)Filter;window=(IVideoWindow)Filter;video=(IBasicVideo2)Filter;
   Apply(mode);DsError.ThrowExceptionForHR(window.put_Owner(owner));window.put_MessageDrain(owner);
   window.put_WindowStyle(WindowStyle.Child|WindowStyle.ClipChildren|WindowStyle.ClipSiblings);
   this.owner=owner;PassMouseToOwner();window.put_AutoShow(OABool.True);
  }catch{Marshal.ReleaseComObject(Filter);Filter=null;throw;}
 }
 public void Apply(int mode) {
  IntPtr p=Marshal.AllocHGlobal(512);
  try {
   for(int i=0;i<512;i++)Marshal.WriteByte(p,i,0);
   settings.GetSettings(p);
   // Native Settings_t bools use one byte; following int fields are four-byte aligned.
   Marshal.WriteByte(p,0,1); // bUseD3D11
   Marshal.WriteByte(p,1,(byte)(stats?1:0));
   Marshal.WriteInt32(p,8,8); // TEXFMT_8INT
   for(int i=12;i<16;i++)Marshal.WriteByte(p,i,1); // enable hardware video processor for YUY2/NV12
   Marshal.WriteInt32(p,16,0); // deinterlacing off for progressive capture
   Marshal.WriteByte(p,20,0);Marshal.WriteByte(p,21,1);
   Marshal.WriteInt32(p,24,mode==2?4:0); // request Super Resolution up to 1440p input
   Marshal.WriteByte(p,28,0); // no RTX HDR conversion
   Marshal.WriteInt32(p,36,4);Marshal.WriteInt32(p,40,5); // Lanczos3 / Lanczos fallback
   Marshal.WriteByte(p,44,0);Marshal.WriteByte(p,52,0);Marshal.WriteByte(p,53,0);Marshal.WriteByte(p,54,0);
   Marshal.WriteByte(p,57,0);Marshal.WriteInt32(p,60,0); // preserve desktop HDR state
   settings.SetSettings(p);
  }finally{Marshal.FreeHGlobal(p);}
 }
 IntPtr owner;
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
 [DllImport("user32.dll")]static extern bool EnableWindow(IntPtr h,bool enable);
 [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
 // MPCVR ignores WS_DISABLED in put_WindowStyle. Disable its VRWindow directly so mouse input falls through
 // to the player form: drag-move, double-click and right-click then work without the message drain.
 void PassMouseToOwner() {IntPtr h=FindWindowEx(owner,IntPtr.Zero,"VRWindow",null);if(h!=IntPtr.Zero && IsWindowEnabled(h))EnableWindow(h,false);}
 public void Resize(Rectangle r) {
  PassMouseToOwner();
  window.SetWindowPosition(0,0,r.Width,r.Height);int w,h;
  if(video.GetVideoSize(out w,out h)<0||w<=0||h<=0){w=1920;h=1080;}
  double scale=Math.Min(r.Width/(double)w,r.Height/(double)h);int dw=(int)(w*scale),dh=(int)(h*scale);
  video.SetDestinationPosition((r.Width-dw)/2,(r.Height-dh)/2,dw,dh);
 }
 public void ToggleStats(int mode) {stats=!stats;Apply(mode);}
 public int DrawBitmap(IntPtr dc,NormalizedRect dest) {
  if(bitmap==null) {
   Guid service=new Guid("073CD2FC-6CF4-40B7-8859-E89552C841F8"),id=typeof(MfMixerBitmap).GUID;object result;
   var get=Filter as MfGetService;if(get!=null && get.GetService(ref service,ref id,out result)>=0)bitmap=(MfMixerBitmap)result;
  }
  if(bitmap==null)return unchecked((int)0x80004002);
  var img=new AlphaImage();img.FromDC=1;img.DC=dc;img.Parameters.Flags=0x4|0x8|0x20;
  img.Parameters.Source=new BitmapRect{Left=0,Top=0,Right=240,Bottom=64};img.Parameters.Destination=new BitmapDestination{Left=dest.left,Top=dest.top,Right=dest.right,Bottom=dest.bottom};img.Parameters.Alpha=0.94f;
  return bitmap.SetAlphaBitmap(ref img);
 }
 public void HideBitmap(){if(bitmap!=null)bitmap.ClearAlphaBitmap();}
 public void Detach(){if(window!=null){window.put_Visible(OABool.False);window.put_MessageDrain(IntPtr.Zero);window.put_Owner(IntPtr.Zero);}if(bitmap!=null){bitmap.ClearAlphaBitmap();Marshal.ReleaseComObject(bitmap);}window=null;video=null;settings=null;bitmap=null;Filter=null;}
}
