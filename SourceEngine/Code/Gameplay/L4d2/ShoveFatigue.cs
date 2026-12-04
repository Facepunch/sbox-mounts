namespace Source1.L4d2;

[Hide]
public sealed class ShoveFatigue : Component
{
	const int FreePenalty = 5;
	const int MaxPenalty = 8;
	const float RecoveryTime = 4f;
	double _readyAt;
	int _penalty = -1;

	protected override void OnAwake() => Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;

	internal bool TryShove( Weapon weapon, float interval )
	{
		var rest = Time.NowDouble - _readyAt;
		if ( rest < 0 )
		{
			weapon.SetNextSecondaryFire( (float)-rest );
			return false;
		}

		var recovered = (int)System.Math.Min( rest * MaxPenalty / RecoveryTime, MaxPenalty + 1 );
		_penalty = System.Math.Clamp( _penalty + 1 - recovered, 0, MaxPenalty );
		var delay = interval + System.Math.Max( 0, _penalty - FreePenalty ) / (float)(MaxPenalty - FreePenalty);
		_readyAt = Time.NowDouble + delay;
		weapon.SetNextSecondaryFire( delay );
		return true;
	}
}
