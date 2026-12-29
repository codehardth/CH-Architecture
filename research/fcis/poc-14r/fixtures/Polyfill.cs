extern alias copy;
namespace Shop;

public static class Polyfill
{
    [copy::System.Diagnostics.Contracts.Pure] public static int Copy(int x) => x; // Contract
    [System.Diagnostics.Contracts.Pure] public static int Real(int x) => x; // Contract
}
