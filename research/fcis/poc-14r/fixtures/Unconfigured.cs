namespace Shop;

public static class Custom
{
    [JetBrains.Annotations.Pure] public static int Tool(int x) => x; // Namesake
    [MyCompany.Domain.Pure] public static int Domain(int x) => x; // Namesake
    [System.Diagnostics.Contracts.Pure] public static int Framework(int x) => x; // Contract
    [return: MyCompany.Domain.Pure] public static int Return(int x) => x; // Namesake
}
public sealed record Line([property: MyCompany.Domain.Pure] int Units); // Namesake
