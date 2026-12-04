namespace Source1.L4d2;

public sealed class PumpShotgun : L4d.Firearm
{
	// Retail schedules the next attack after cycling the pump on both models.
	internal override float ScriptCycleTime( float cycle ) => 0.875f;
}
