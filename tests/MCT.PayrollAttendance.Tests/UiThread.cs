using System.Runtime.ExceptionServices;
using MCT.PayrollAttendance.Controls;

namespace MCT.PayrollAttendance.Tests;

/// <summary>Windows Forms needs one STA thread with a message loop; test threads are neither.</summary>
internal static class UiThread
{
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                // Without Application.Run, DoEvents removes the context that brings awaited code back to this thread.
                WindowsFormsSynchronizationContext.AutoInstall = false;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                action();
                Application.DoEvents();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    /// <summary>Keeps the window running until every screen has its data.</summary>
    public static void WaitForData()
    {
        long giveUpAt = Environment.TickCount64 + 20_000;
        do
        {
            Assert.True(Environment.TickCount64 < giveUpAt, "A screen never finished loading.");
            Application.DoEvents();
            Thread.Sleep(1);
        }
        while (ScreenLoader.IsBusy);
        Application.DoEvents();
    }

    /// <summary>Shows a window outside the visible screen, waits for its data, and returns what it painted.</summary>
    public static Bitmap Paint(Form form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, -20000);
        form.ShowInTaskbar = false;
        form.Show();
        WaitForData();
        var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
        return bmp;
    }
}
