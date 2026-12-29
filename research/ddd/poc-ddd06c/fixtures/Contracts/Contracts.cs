namespace Domain;

public interface IAggregateRoot { }
public interface ICustom { }
public interface IDerived : ICustom { }
public interface IRoot<T> { }
public interface IShared { }
public abstract class AggregateRoot { }
public abstract class AggregateRoot<T> { }
public abstract class AggregateRoot<T, U> { }
public abstract class Middle<T> : AggregateRoot<T>, IDerived { }
public abstract class CustomRoot { }
public abstract class Entity<T> { public T Id { get; init; } }
public abstract class ValueObject { }
