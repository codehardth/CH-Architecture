using System;
namespace Shop;

public class Parent { protected int legacy; }
public class Order : Parent
{
    private int units;
    public int Total { get; private set; }
    public virtual int Virtual { get; set; }
    private int Custom { set => units = value; } // block custom-body
    private static int shared; // block static-declaration
    public Order(int count) => units = count; // clean constructor
    public static Order New() => new Order(1) { Total = 1 }; // clean fresh
    public void Set(int n) => this.Total = n; // self property
    public void Add() => units++; // self field
    public void Adjust() => Total += 2; // self compound
    public void Other(Order other) => other.Total = 2; // block argument
    public void Alias() { var alias = this; alias.units = 3; } // block alias
    public void Global() => shared = 2; // block+block static
    public Action Later() => () => units++; // block closure
    public void Local() { void Update() => units++; Update(); } // block local
    public void Array(int[] xs) => xs[0] = 1; // block array
    public void Ref(ref int n) => n = 1; // block byref
    public void Inherited() => legacy++; // block base
    public void Dispatch() => Virtual = 1; // block+review virtual
    public void Setter() => Custom = 1; // block custom-call
    private Order child;
    public void Nested() => child.Total = 1; // block nested
    public void Stamp() => Total = DateTime.UtcNow.Day; // self+block mixed
    public int Day() => DateTime.UtcNow.Day; // block clock
    public Guid Id() => Guid.NewGuid(); // block guid
    public void Log() => Console.WriteLine("new"); // block io
    public int Callback(Func<int> f) => f(); // review callback
}
public class Invoice
{
    private int count;
    public void Increment() => count++; // block unlisted
}
