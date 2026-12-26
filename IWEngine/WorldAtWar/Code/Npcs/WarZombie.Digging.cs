namespace WorldAtWar;

// The dirt or water that flies around when one climbs out of the ground
public sealed partial class WarZombie
{
	const string DirtBurst = "maps/mp_maps/fx_mp_zombie_hand_dirt_burst", DirtBillow = "maps/mp_maps/fx_mp_zombie_body_dirt_billowing", DirtFall = "maps/mp_maps/fx_mp_zombie_body_dust_falling";
	const string WaterBurst = "maps/zombie/fx_zombie_body_wtr_burst", WaterBillow = "maps/zombie/fx_zombie_body_wtr_billowing", WaterFall = "maps/zombie/fx_zombie_body_wtr_falling";
	const float BillowDelay = 0.25f, FallTime = 7.5f, FallStep = 0.1f, WetReach = 80;
	/// <summary>With many others around, less of it is enough.</summary>
	const int BusyEffects = 250;

	bool _digging, _billowed, _wet;
	TimeSince _sinceDig;
	TimeUntil _nextFall;

	void BeginDigging()
	{
		if ( Application.IsDedicatedServer ) return;
		_wet = ZombiesMode.IsWet( WorldPosition, WetReach );
		(_digging, _billowed, _sinceDig, _nextFall) = (true, false, 0, 0);
		EffectSystem.Play( Scene, _wet ? WaterBurst : DirtBurst, WorldPosition + Vector3.Up * Game.Random.Float( 5, 10 ) );
		(Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( "zombie_spawn", WorldPosition );
	}

	void Dig()
	{
		if ( !_digging ) return;
		if ( Dying || _sinceDig > FallTime )
		{
			_digging = false;
			return;
		}
		if ( !_billowed && _sinceDig > BillowDelay )
		{
			_billowed = true;
			EffectSystem.Play( Scene, _wet ? WaterBillow : DirtBillow, WorldPosition + new Vector3( Game.Random.Float( -10, 10 ), Game.Random.Float( -10, 10 ), Game.Random.Float( 5, 10 ) ) );
		}
		if ( !_nextFall || PlaceOf( "j_spineupper" ) is not { } place ) return;
		_nextFall = EffectSystem.Get( Scene )?.Count > BusyEffects ? FallStep * 4 : FallStep;
		EffectSystem.Play( Scene, _wet ? WaterFall : DirtFall, place );
	}
}
