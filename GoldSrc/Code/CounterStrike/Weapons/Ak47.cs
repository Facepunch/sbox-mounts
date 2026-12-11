using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Hide]
public abstract class Ak47Weapon : CounterStrikeRifle
{
	internal override float AccuracyDivisor => 200;
	internal override float AccuracyOffset => 0.35f;
	internal override float MaxAccuracy => 1.25f;
	internal override float StandingSpread => 0.0275f;
	internal override float MovingPenalty => 0.04f;
	internal override float RangeModifier => 0.98f;
	internal override (string Name, float? Delay) IdleAnimation => ("idle1", 20);

	internal override void Configure()
	{
		base.Configure();
		PrimaryDelay = 0.0955f;
		ReloadTime = 2.45f;
		Ballistics = new() { Damage = 36, Range = 8192, Radius = 0 };
	}
}
