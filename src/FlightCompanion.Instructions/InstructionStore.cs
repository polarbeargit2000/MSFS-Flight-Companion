namespace FlightCompanion.Instructions;

/// <summary>
/// The instruction definitions, grouped by category. The values for them live in the steps of an
/// <see cref="InstructionSequence"/>. Flight attitude is built; waypoint, taxi and ATC instructions are added here
/// later with <see cref="Add"/>, and every step then covers them automatically.
/// </summary>
public sealed class InstructionStore
{
    private readonly List<Instruction> _all = new();

    public InstructionStore()
    {
        Heading = Register(new HeadingInstruction());
        Airspeed = Register(new AirspeedInstruction());
        Altitude = Register(new AltitudeInstruction());
        VerticalSpeed = Register(new VerticalSpeedInstruction());
    }

    public HeadingInstruction Heading { get; }
    public AirspeedInstruction Airspeed { get; }
    public AltitudeInstruction Altitude { get; }
    public VerticalSpeedInstruction VerticalSpeed { get; }

    public IReadOnlyList<Instruction> All => _all;

    public IEnumerable<Instruction> InCategory(InstructionCategory category) => _all.Where(i => i.Category == category);

    public Instruction? Find(string id) => _all.FirstOrDefault(i => i.Id == id);

    /// <summary>Registers a new instruction (for categories built later). Ids must be unique.</summary>
    public void Add(Instruction instruction) => Register(instruction);

    private T Register<T>(T instruction) where T : Instruction
    {
        if (_all.Any(i => i.Id == instruction.Id))
            throw new ArgumentException($"An instruction with id {instruction.Id} is already registered.");
        _all.Add(instruction);
        return instruction;
    }
}
