using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Hide]
public sealed class FlashbangProjectile : CounterStrikeTimedGrenade
{
	internal static void Throw( GameObject owner, Vector3 origin, Vector3 velocity, GameMount mount ) =>
		ThrowTimed<FlashbangProjectile>( owner, origin, velocity, mount, "Flashbang", "w_flashbang" );

	internal override void Detonate() => FlashbangEffects.Flash( GameObject, ContentMount, TraceFloor() );
}
