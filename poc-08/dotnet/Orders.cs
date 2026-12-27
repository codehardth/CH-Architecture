using System.Data.Common;

namespace Domain;

public static class Orders
{
    public static object? Read(DbCommand cmd) => cmd.ExecuteScalar();
    public static int Write(DbCommand cmd) => cmd.ExecuteNonQuery();
    public static object? Opaque(IStore store) => store.Read();
    public static string Describe() => "SELECT 1";
}

public interface IStore
{
    object? Read();
}
