namespace Atoll.Controls;

public sealed class SpringValue
{
    private const double MaxSubStep = 0.004;

    public double Value { get; private set; }
    public double Target { get; set; }
    public double Velocity { get; set; }
    public double Stiffness { get; set; }
    public double Damping { get; set; }
    public double Tolerance { get; set; }

    public SpringValue(double initial, double stiffness = 380.0, double damping = 34.0, double tolerance = 0.08)
    {
        Value = initial;
        Target = initial;
        Stiffness = stiffness;
        Damping = damping;
        Tolerance = tolerance;
    }

    public bool IsSettled =>
        Math.Abs(Target - Value) < Tolerance && Math.Abs(Velocity) < Tolerance;

    public void Snap(double value)
    {
        Value = value;
        Target = value;
        Velocity = 0;
    }

    public void Impulse(double deltaVelocity)
    {
        Velocity += deltaVelocity;
    }

    public bool Step(double dtSeconds)
    {
        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }

        var remaining = Math.Clamp(dtSeconds, 0, 0.25);
        while (remaining > 0)
        {
            var dt = Math.Min(remaining, MaxSubStep);
            var displacement = Value - Target;
            var force = -Stiffness * displacement - Damping * Velocity;
            Velocity += force * dt;
            Value += Velocity * dt;
            remaining -= dt;
        }

        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }

        return true;
    }
}
