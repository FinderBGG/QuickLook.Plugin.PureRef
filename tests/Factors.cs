using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using QuickLook.Plugin.PureRef;

// One fresh process per cell. No window, reuse, detail requests or induced collection.
static class Factors
{
    [STAThread]static void Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        var limits=new PreviewLimits{Parallelism=int.Parse(args[2]),MapLocal=args[3]=="map"};
        var process=Process.GetCurrentProcess();
        var start=Stopwatch.StartNew();
        var board=SceneLoader.Run(args[0],CancellationToken.None,limits,_=>{});
        start.Stop();
        process.Refresh();
        var t=board.Timing;
        if(board.Images!=51 || board.Skipped!=0 || (t.TemporaryBytes==0)!=limits.MapLocal)
            throw new Exception("Unexpected board or storage path");
        Console.WriteLine("{0},{1},{2},{3},{4:F2},{5:F2},{6:F2},{7:F2},{8},{9},{10},{11}",
            args[1],typeof(SceneLoader).Assembly.GetName().Version,limits.Parallelism,args[3],
            start.Elapsed.TotalMilliseconds,process.PeakWorkingSet64/1048576.0,
            process.WorkingSet64/1048576.0,process.PrivateMemorySize64/1048576.0,
            t.SnapshotMs,t.DecodeMs,t.TemporaryBytes,board.Images);
        GC.KeepAlive(board);
    }
}
