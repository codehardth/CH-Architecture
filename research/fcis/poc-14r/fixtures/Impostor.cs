extern alias copy;
namespace Shop;

public static class Impostor
{
    [copy::System.Diagnostics.Contracts.Pure] public static int Copy(int x) => x; // Namesake
    [System.Diagnostics.Contracts.Pure] public static int Real(int x) => x; // Contract
}
