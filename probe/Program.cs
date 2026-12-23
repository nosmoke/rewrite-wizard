using System.Diagnostics; using System.IO; using System.Windows.Automation; using System.Windows.Automation.Text; using System.Runtime.InteropServices;
[DllImport("user32.dll")] static extern nint GetForegroundWindow();
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint w, out uint p);
var dir=Directory.CreateTempSubdirectory().FullName; var page=Path.Combine(dir,"page.html");
File.WriteAllText(page,"""
<!doctype html><title>Probe</title><body style="font:16px sans-serif"><h1>Some page</h1>
<input id=line value="A single line with a mistke in it" size=50><br><input id=pass type=password value="secret words are here"><br>
<textarea id=area rows=4 cols=60>First line with a mistke here.
Second line are fine.</textarea>
<div id=rich contenteditable role=textbox aria-multiline=true style="border:1px solid;width:500px;height:120px"><div>Some <b>bold</b> text with a mistke.</div><div>Another <a href="https://example.com">link</a> are here.</div></div>
<div id=plain contenteditable style="border:1px solid;width:500px;height:60px">No role on this one with a mistke</div>
<script>const f=location.hash.slice(1);if(f)setTimeout(()=>document.getElementById(f).focus(),500)</script>
""");
var txt=Path.Combine(dir,"note.txt"); File.WriteAllText(txt,"First line with a mistke here.\r\nSecond line are fine.");
string chrome=@"C:\Program Files\Google\Chrome\Application\chrome.exe", edge=@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
void Show(string label){ var sw=Stopwatch.StartNew(); try{
 var e=AutomationElement.FocusedElement; var c=e.Current; GetWindowThreadProcessId(GetForegroundWindow(),out var pid); string name="?"; try{name=Process.GetProcessById((int)pid).ProcessName;}catch{}
 Console.WriteLine($"[{label}] front={name} type={c.ControlType.ProgrammaticName} class={c.ClassName} fw={c.FrameworkId} name='{c.Name}' id={c.AutomationId} pass={c.IsPassword} rect={c.BoundingRectangle} patterns={string.Join(",",e.GetSupportedPatterns().Select(p=>p.ProgrammaticName))}");
 var up=e; var chain=""; for(var i=0;i<30;i++){ up=TreeWalker.RawViewWalker.GetParent(up); if(up==null)break; chain+=" > "+up.Current.ControlType.ProgrammaticName.Replace("ControlType.","")+(up.Current.ClassName.Length>0?"("+up.Current.ClassName+")":""); } Console.WriteLine("   up:"+chain);
 if(e.TryGetCurrentPattern(ValuePattern.Pattern,out var v)) Console.WriteLine($"   value ro={((ValuePattern)v).Current.IsReadOnly} '{((ValuePattern)v).Current.Value}'");
 if(e.TryGetCurrentPattern(TextPattern.Pattern,out var t)){ var d=((TextPattern)t).DocumentRange; var s=d.GetText(5000); Console.WriteLine($"   text '{s.Replace("\r","\\r").Replace("\n","\\n")}'");
  var at=s.IndexOf("mistke"); if(at>=0){ var r=d.Clone(); r.MoveEndpointByRange(TextPatternRangeEndpoint.End,d,TextPatternRangeEndpoint.Start); var m=r.Move(TextUnit.Character,at); r.MoveEndpointByUnit(TextPatternRangeEndpoint.End,TextUnit.Character,6); Console.WriteLine($"   by chars moved={m} '{r.GetText(-1)}'");
   var f=d.FindText("mistke",false,false); Console.WriteLine($"   find '{f?.GetText(-1)}' rects={string.Join(";",f?.GetBoundingRectangles().Select(x=>x.ToString())??[])}"); (f??r).Select(); Thread.Sleep(150); Console.WriteLine("   selected '"+string.Join("|",((TextPattern)t).GetSelection().Select(x=>x.GetText(-1)))+"'");
   System.Windows.Forms.SendKeys.SendWait("mistake"); Thread.Sleep(400); Console.WriteLine($"   after '{((TextPattern)t).DocumentRange.GetText(5000).Replace("\r","\\r").Replace("\n","\\n")}'"); } }
 }catch(Exception x){Console.WriteLine($"[{label}] {x.GetType().Name} {x.Message}");} Console.WriteLine($"   {sw.ElapsedMilliseconds} ms"); }
foreach(var (n,exe) in new[]{("chrome",chrome),("edge",edge)}) foreach(var id in new[]{"line","pass","area","rich","plain",""}){
 if(!File.Exists(exe)){Console.WriteLine("missing "+exe);break;}
 var p=Process.Start(new ProcessStartInfo(exe,$"--user-data-dir=\"{dir}\\{n}{id}\" --no-first-run --no-default-browser-check --disable-sync --window-position=20,20 --window-size=900,650 \"file:///{page.Replace('\\','/')}#{id}\"")); Thread.Sleep(5000);
 try{_=AutomationElement.FocusedElement.Current.Name;}catch{} Thread.Sleep(1500); Show(n+" "+id);
 if(id==""){System.Windows.Forms.SendKeys.SendWait("^l");Thread.Sleep(500);System.Windows.Forms.SendKeys.SendWait("a mistke here");Thread.Sleep(500);Show(n+" address");}
 foreach(var q in Process.GetProcessesByName(n=="edge"?"msedge":"chrome")) try{q.Kill();}catch{} Thread.Sleep(500);
}
Process.Start("notepad.exe",$"\"{txt}\""); Thread.Sleep(3000); Show("notepad"); foreach(var q in Process.GetProcessesByName("notepad")) q.Kill();
