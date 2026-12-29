#pragma warning disable CS0436 // The compiler prefers the copy in this project.
using System.Diagnostics.Contracts;
namespace Shop;

public static class Shadow { [Pure] public static int F(int x) => x; } // Namesake
