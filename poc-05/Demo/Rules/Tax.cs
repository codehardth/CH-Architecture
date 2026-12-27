namespace Shop.Rules;

public static class Tax
{
    public static int Fixed(int amount) => amount + Math.Abs(amount / 10);
    public static int Rate() => DateTime.UtcNow.Day;
    public static int Edit(int[] input) => ++input[0];
    public static int Token() => Environment.TickCount;
    public static int Read() => File.ReadAllText("never-opened.txt").Length;
    public static int ViaGeneric<T>(T item) => Rate();
    public static int Overload(int input) => input + 1;
    public static int Overload(string input) => Rate() + input.Length;
}
