namespace BillingStudy;

// Analyzed by the 14L probe. Never execute fixture IO.
public static class Services
{
    static int Price(int units) => units * 100;
    static int Store(int amount)
    {
        File.WriteAllText("fixture.txt", "saved");
        return amount;
    }
    static int With(int amount, Func<int, int> finish) => finish(amount);
    static int Identity(int value) => value;

    public static int Calculate(int units) => Price(units);
    public static int Persist(int total) => Store(total);
    public static int Coordinate(int units) => Persist(Calculate(units));
    public static int Fixed(int units) => With(Price(units), Identity);
    public static int Hidden(int units) => With(Price(units), Store);
    public static int Mixed(int units) => Store(Price(units));
    public static int Unknown(int units, Func<int, int> next) => With(Price(units), next);
    public static int Recursive(int units) => units > 0 ? Recursive(units - 1) : Price(units);
}
