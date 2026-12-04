namespace Atoll.Controls;

public sealed class SpringValue
{
    public double Value { get; private set; }
    public double Target { get; set; }
    public double Velocity { get; set; }
    public double Stiffness { get; set; }
    public double Damping { get; set; }

    public SpringValue(double initial, double stiffness = 380.0, double damping = 34.0)
    {
        Value = initial;
        Target = initial;
        Stiffness = stiffness;
        Damping = damping;
    }

    public bool IsSettled =>
        Math.Abs(Target - Value) < 0.08 && Math.Abs(Velocity) < 0.08;

    public void Snap(double value)
    {
        Value = value;
        Target = value;
        Velocity = 0;
    }

    public bool Step(double dtSeconds)
    {
        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }

        var dt = Math.Clamp(dtSeconds, 0.001, 0.032);
        var displacement = Value - Target;
        var force = -Stiffness * displacement - Damping * Velocity;
        Velocity += force * dt;
        Value += Velocity * dt;

        if (Math.Abs(Target - Value) < 0.08 && Math.Abs(Velocity) < 0.08)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }

        return true;
    }
}
