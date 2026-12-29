extern alias left;
extern alias right;

namespace Shop;

public static class TwoAliases
{
    [left::MyCompany.Domain.Pure] public static int Left(int x) => x; // Ambiguous
    [right::MyCompany.Domain.Pure] public static int Right(int x) => x; // Ambiguous
}
