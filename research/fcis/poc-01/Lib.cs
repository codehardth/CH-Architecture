public sealed class IsPureAttribute : System.Attribute {}
namespace Lib {
    public static class Proxy {
        public static int Read()=>System.Environment.TickCount;
        public static int Twice(int x)=>x*2;
    }
}
