namespace Shop;

public static class Custom
{
    [JetBrains.Annotations.Pure] public static int Tool(int x) => x; // Contract
    [MyCompany.Domain.Pure] public static int Domain(int x) => x; // Contract
    [System.Diagnostics.Contracts.Pure] public static int Framework(int x) => x; // Contract
    [return: MyCompany.Domain.Pure] public static int Return(int x) => x; // UnsupportedTarget
}
public sealed record Line([property: MyCompany.Domain.Pure] int Units); // Contract
public record struct Position([property: MyCompany.Domain.Pure] int Units); // Contract
