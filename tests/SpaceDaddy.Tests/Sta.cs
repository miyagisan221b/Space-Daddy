namespace SpaceDaddy.Tests;

/// <summary>Windows controls only work on this kind of thread.</summary>
public static class Sta
{
    public static void Run(Action test)
    {
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                problem = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(problem is null, problem?.ToString());
    }
}
