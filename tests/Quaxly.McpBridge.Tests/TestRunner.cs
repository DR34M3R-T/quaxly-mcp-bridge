internal static class TestRunner
{
    private static int _passed;
    private static int _failed;

    public static void Run(string name, Action test)
    {
        try
        {
            test();
            Console.WriteLine($"[PASS] {name}");
            _passed++;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
            _failed++;
        }
    }

    public static void AssertEqual<T>(T expected, T actual, string message = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{message} Expected <{expected}>, got <{actual}>.");
        }
    }

    public static void AssertTrue(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void AssertFalse(bool condition, string message)
    {
        if (condition) throw new Exception(message);
    }

    public static int PrintSummaryAndGetExitCode()
    {
        Console.WriteLine($"Summary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }
}
