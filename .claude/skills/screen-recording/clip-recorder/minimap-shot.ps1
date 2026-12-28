param([string]$Out)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public static class W {
 public delegate bool P(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] public static extern bool EnumWindows(P p, IntPtr l);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out R r);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
 [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [StructLayout(LayoutKind.Sequential)] public struct R { public int L,T,Rt,B; }
 public static IntPtr Find(string t, string c) { IntPtr f=IntPtr.Zero; EnumWindows((h,l)=>{ var s=new StringBuilder(200); GetWindowText(h,s,200); var k=new StringBuilder(200); GetClassName(h,k,200); if(s.ToString()==t && k.ToString().StartsWith(c) && IsWindowVisible(h)){f=h;return false;} return true;}, IntPtr.Zero); return f; }
}
"@
[void][W]::SetProcessDPIAware()
$h=[W]::Find("Minimap","WindowsForms"); if($h -eq [IntPtr]::Zero){"no minimap window";exit 1}
$r=New-Object W+R; [void][W]::GetWindowRect($h,[ref]$r); "window $($r.L),$($r.T) to $($r.Rt),$($r.B); has the focus: $([W]::GetForegroundWindow() -eq $h)"
$g=[W]::Find("Diablo II: Resurrected",""); if($g -ne [IntPtr]::Zero){$q=New-Object W+R;[void][W]::GetWindowRect($g,[ref]$q);"game $($q.L),$($q.T) to $($q.Rt),$($q.B)"}
[void][W]::GetClientRect($h,[ref]$r)
$b=New-Object Drawing.Bitmap $r.Rt,$r.B; $d=[Drawing.Graphics]::FromImage($b); $dc=$d.GetHdc(); [void][W]::PrintWindow($h,$dc,3); $d.ReleaseHdc($dc); $b.Save($Out)
