using System.Diagnostics;
using System.Globalization;
using EmailValidation;
using Soenneker.Email.Parser;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int Samples = 11;
const int Iterations = 200_000;
Console.WriteLine($".NET {Environment.Version} {Environment.OSVersion} | median of {Samples} warmed batches of {Iterations:N0} | EmailValidation 1.4.0");
Console.WriteLine("Case,Soenneker ns,EmailValidation ns,Speedup,Soenneker B/op,EmailValidation B/op,Accepted per set (S/E)");
Compare("ASCII", ["user@example.com", "amy+june@foo.co.uk", "test.1234@sub.example.net", "ops@a.io", "orders-eu@my-domain.org",
    "customer_department/shipping=priority@example.com", "xyz@EXAMPLE.COM", "first.last@domain.travel"]);
Compare("Invalid ASCII", ["user..name@example.net", "a@", "@x.io", "x @example.com", "user@-example.com",
    "missing.example.org", "a@example..org", "a@foo.com."]);
Compare("Quoted", ["\"a b\"@example.com", "\"name@here\"@mail.org", "\"a\\\"b\"@a.com", "\"a\\\\b\"@x.net"]);
Compare("UTF-8 local", ["δοκιμή@example.com", "用户+标签@example.org", "नमस्ते@example.com", "🌎@foo.io"]);
Compare("IDN", ["用户@例子.公司", "δοκιμή@παράδειγμα.δοκιμή", "mail@bücher.de", "مستخدم@مثال.إختبار"]);
Compare("Contextual IDN", ["one@l·l.cat", "two@نامه‌ای.ir", "three@क्‍ष.in", "four@カ・ナ.jp"]);
Compare("A-label", ["test@xn--bcher-kva.de", "user@xn--fsqu00a.xn--55qx5d"]);
Compare("IP literal", ["postmaster@[127.0.0.1]", "a@[IPv6:2001:db8::1]", "b@[IPv6:::1]", "a@[IPv6:::ffff:192.0.2.1]"]);
var mixed = Enumerable.Range(0, 1024).Select(i => (i % 10) switch
{
    0 => $"buyer{i}@bad..example",
    1 => $"élève{i}@exemple.fr",
    2 => $"测试{i}@例子.中国",
    _ => $"first.last+{i}@mail{i % 31}.example.com"
}).ToArray();
Compare("Mixed", mixed);

static void Compare(string name, string[] values)
{
    if (!System.Numerics.BitOperations.IsPow2(values.Length))
        throw new ArgumentException("Benchmark sample counts must be powers of two.");
    int ours = 0, theirs = 0;
    foreach (string value in values)
    {
        bool a = EmailParser.IsValid(value);
        bool b = EmailValidator.Validate(value, false, true);
        if (a) ours++;
        if (b) theirs++;
        if (a != b)
            throw new InvalidOperationException($"Different result for {value}: Soenneker={a}, EmailValidation={b}");
    }
    if (ours != theirs)
        throw new InvalidOperationException("Compare only sets with matching expected results.");
    var times = new double[2, Samples];
    var bytes = new long[2, Samples];
    for (int round = -3; round < Samples; round++)
    {
        for (int turn = 0; turn < 2; turn++)
        {
            int impl = (round + turn) & 1;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            int accepted = impl == 0 ? RunParser(values) : RunBaseline(values);
            long ticks = Stopwatch.GetTimestamp() - start;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (round < 0)
                continue;
            times[impl, round] = ticks * 1e9 / Stopwatch.Frequency / Iterations;
            bytes[impl, round] = allocated;
            GC.KeepAlive(accepted);
        }
    }
    double Time(int i) => Enumerable.Range(0, Samples).Select(j => times[i, j]).Order().ElementAt(Samples / 2);
    double Bytes(int i) => Enumerable.Range(0, Samples).Select(j => bytes[i, j]).Order().ElementAt(Samples / 2) / (double)Iterations;
    Console.WriteLine($"{name},{Time(0):F2},{Time(1):F2},{Time(1) / Time(0):F2}x,{Bytes(0):F3},{Bytes(1):F3},{ours}/{theirs}");
}

static int RunParser(string[] values)
{
    int count = 0;
    for (int i = 0; i < Iterations; i++)
        if (EmailParser.IsValid(values[i & (values.Length - 1)]))
            count++;
    return count;
}

static int RunBaseline(string[] values)
{
    int count = 0;
    for (int i = 0; i < Iterations; i++)
        if (EmailValidator.Validate(values[i & (values.Length - 1)], false, true))
            count++;
    return count;
}
