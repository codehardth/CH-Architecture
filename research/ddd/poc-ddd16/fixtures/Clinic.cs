// Synthetic model. Each class isolates one coding shape. labels.json holds the intended design.
namespace Clinic.Care
{
    public abstract class AggregateRoot;

    // Marked root. A one-line factory feeds the list directly.
    public sealed class Patient : AggregateRoot
    {
        readonly List<Allergy> allergies = new();
        public int Id { get; init; }
        public void Report(string code) => allergies.Add(Allergy.Create(code));
    }
    public sealed class Allergy
    {
        public string Code { get; init; } = "";
        internal static Allergy Create(string code) => new() { Code = code };
    }

    // Unmarked root with an asynchronous repository. The child is named before it is added, then returned.
    public sealed class Visit
    {
        readonly List<Note> notes = new();
        public int Id { get; init; }
        public bool Closed { get; private set; }
        public void Close() => Closed = true;
        public Note Write(string text)
        {
            var note = Note.Create(text);
            notes.Add(note);
            return note;
        }
    }
    public interface IVisitRepository
    {
        Task AddAsync(Visit visit, CancellationToken token);
    }
    public sealed class Note
    {
        public string Text { get; private init; } = "";
        internal static Note Create(string text)
        {
            if (text.Length == 0) throw new ArgumentException("empty");
            return new Note { Text = text };
        }
    }

    // A private method receives the new child from each public entry.
    public sealed class Referral : AggregateRoot
    {
        readonly List<Step> steps = new();
        public void Refer(string clinic) => Append(new Step { Target = clinic });
        public void Recall() => Append(new Step { Target = "origin" });
        void Append(Step step) => steps.Add(step);
    }
    public sealed class Step { public string Target { get; init; } = ""; }

    // Control. The caller supplies a shift that has its own lifecycle.
    public sealed class Roster : AggregateRoot
    {
        readonly List<Shift> shifts = new();
        public void Assign(Shift shift) => shifts.Add(shift);
    }
    public sealed class Shift : AggregateRoot { public int Id { get; init; } }

    // Control. Another object retains the item before the list receives it.
    public sealed class Plan : AggregateRoot
    {
        readonly List<Exercise> exercises = new();
        public void Prescribe()
        {
            var item = new Exercise();
            Library.Keep(item);
            exercises.Add(item);
        }
    }
    public sealed class Exercise;
    public static class Library
    {
        static Exercise? last;
        public static void Keep(Exercise item) => last = item;
    }

    // Marked for technical reasons. The intended design treats it as a log.
    public sealed class AccessLog : AggregateRoot { public int Id { get; init; } }

    // No design statement exists.
    public sealed class Attachment : AggregateRoot { public int Id { get; init; } }
}

namespace Clinic.Care.Events
{
    public sealed record VisitClosed(int Id);
    public sealed class VisitHandler { public void Handle(VisitClosed message) { } }
}

namespace Clinic.Billing
{
    // The factory fills a new owner through a local variable.
    public sealed class Bill : Care.AggregateRoot
    {
        readonly List<Charge> charges = new();
        public int Id { get; init; }
        public static Bill Create(int id, IEnumerable<decimal> amounts)
        {
            var bill = new Bill { Id = id };
            foreach (var amount in amounts) bill.charges.Add(Charge.Create(amount));
            return bill;
        }
    }
    public sealed class Charge
    {
        public decimal Amount { get; init; }
        internal static Charge Create(decimal amount) => new() { Amount = amount };
    }
}
