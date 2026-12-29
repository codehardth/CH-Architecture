namespace Shop.Shell;

public static class App
{
    public static decimal Total(decimal goods, decimal shipping) =>
        new Core.Money(goods).Plus(new Core.Money(shipping)).Amount;
}
