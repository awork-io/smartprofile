using System.Runtime.CompilerServices;

// One busy thread and one waiting thread, until the test stops the process.
new Thread(() => Thread.Sleep(Timeout.Infinite)) { IsBackground = true }.Start();
Console.WriteLine("ready");
while (true)
{
    Workload.CountPrimes(20_000);
}

static class Workload
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int CountPrimes(int limit)
    {
        var count = 0;
        for (var number = 2; number < limit; number++)
        {
            var divisor = 2;
            while (divisor * divisor <= number && number % divisor != 0)
            {
                divisor++;
            }
            count += divisor * divisor > number ? 1 : 0;
        }
        return count;
    }
}
