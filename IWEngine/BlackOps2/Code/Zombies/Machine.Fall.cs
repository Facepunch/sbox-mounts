namespace BlackOps2;

// On some maps, machines come down from the sky
public sealed partial class Machine
{
	const string Trail = "maps/zombie/fx_zmb_trail_perk_meteor", Crash = "explosions/fx_zm_nuked_exp_perk_impact_ext", Wave = "explosions/fx_zm_nuked_exp_perk_impact_int_shockwave";
	/// <summary>Zombies this close don't survive it.</summary>
	const float CrashRadius = 500;

	/// <summary>It's still on its way.</summary>
	[Sync( SyncFlags.FromHost )] public bool Falls { get; private set; }
	/// <summary>It stands where it is, and isn't a box that has left.</summary>
	internal bool IsThere => !Falls && Kind is { Hangs: false } && Box is not { State: BoxState.Gone };

	Vector3[] _path;
	float[] _speeds;
	int _leg;
	bool _fell;
	SoundHandle _roar;

	/// <summary>Come down along some points, on the host.</summary>
	internal void Fall( Vector3[] path, float[] speeds )
	{
		(_path, _speeds, _leg) = (path, speeds, 0);
		WorldPosition = path[0];
		Falls = true;
	}

	Ride _ride;
	Transform _seat;

	/// <summary>Go along with the lift that it was made for, on the host.</summary>
	internal void Board()
	{
		_ride = Scene.GetAllComponents<Ride>().FirstOrDefault( x => x.Plan is { Kind: RideKind.Lift } plan && plan.Home.Position.Distance( WorldPosition ) < 1 );
		if ( _ride is null ) return;
		_seat = _ride.Plan.Home.ToLocal( WorldTransform );
		GoAlong();
		Transform.ClearInterpolation();
	}

	void GoAlong()
	{
		var at = _ride.WorldTransform.ToWorld( _seat );
		if ( !at.Position.AlmostEqual( WorldPosition, 0.001f ) ) WorldPosition = at.Position;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && _ride.IsValid() ) GoAlong();
		if ( !Falls || !Networking.IsHost || _path is null ) return;
		float left = _speeds[_leg] * Time.Delta;
		while ( left > 0 )
		{
			var way = _path[_leg + 1] - WorldPosition;
			if ( way.Length > left )
			{
				WorldPosition += way.Normal * left;
				return;
			}
			left -= way.Length;
			WorldPosition = _path[++_leg];
			if ( _leg < _path.Length - 1 ) continue;
			_path = null;
			Falls = false;
			Transform.ClearInterpolation();
			ZombiesMode.Current?.Crush( WorldPosition, CrashRadius );
			return;
		}
	}

	protected override void OnUpdate()
	{
		TendPower();
		if ( Falls == _fell ) return;
		_fell = Falls;
		if ( Falls )
		{
			EffectSystem.PlayOn( Scene, Trail, () => this.IsValid() && Falls ? WorldTransform : null, 60 );
			_roar = Mount?.Sounds?.Play( "zmb_perks_incoming_loop", GameObject, Vector3.Zero );
			return;
		}
		_roar?.Stop( 0.2f );
		_roar = null;
		EffectSystem.Play( Scene, Crash, WorldPosition );
		EffectSystem.Play( Scene, Wave, WorldPosition );
		if ( Mount?.Sounds is not { } sounds ) return;
		sounds.PlayAt( "zmb_perks_incoming_land", WorldPosition );
		sounds.PlayAt( "zmb_perks_incoming_land_explode", WorldPosition );
		sounds.PlayAt( "zmb_perks_power_on", WorldPosition );
	}

	protected override void OnDestroy() => _roar?.Stop();
}
