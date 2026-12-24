namespace BlackOps2;

// Common zombies dig themselves out of the ground
public sealed partial class Zombie
{
	const string DirtBurst = "maps/zombie/fx_mp_zombie_hand_dirt_burst", DirtBillow = "maps/zombie/fx_mp_zombie_body_dirt_billowing", DustFall = "maps/zombie/fx_mp_zombie_body_dust_falling";
	const string DugUp = "zmb_zombie_spawn", DustBone = "j_spineupper";
	const float BillowDelay = 0.25f, DustStep = 0.3f, DustTime = 5.5f;
	/// <summary>Bodies whose hips are lower than this stay in the ground.</summary>
	const float Buried = 4;

	/// <summary>Ways out, from slow to fast.</summary>
	[Property] public List<ZombieClip> Rises { get; set; } = [];
	/// <summary>For those who die before they are out, and those who are almost there.</summary>
	[Property] public List<ZombieClip> BuriedDeaths { get; set; } = [];
	[Property] public List<ZombieClip> RisingDeaths { get; set; } = [];

	ZombieClip _rise;
	bool _rose;
	TimeUntil _risen;
	int _digs;
	Collider _hull;

	bool IsRising => _rise is not null && (!_rose || !_risen);
	/// <summary>Whether this machine shows it coming out, or dying before it was out.</summary>
	bool IsInGround => IsClipOf( Rises ) || IsClipOf( BuriedDeaths ) || IsClipOf( RisingDeaths );
	bool IsClipOf( List<ZombieClip> clips ) => Clip is not null && clips.Exists( x => x.Name == Clip );

	/// <summary>Pick a way out that suits how fast it is.</summary>
	void ChooseRise()
	{
		if ( Rises.Count == 0 ) return;
		var fitting = _pace < 0 ? [] : Rises.Where( x => PaceOf( x ) == _pace ).ToArray();
		_rise = fitting.Length > 0 ? Game.Random.FromArray( fitting ) : Rises[^1];
		if ( Hunts && ZombiesMode.Current?.Prey( WorldPosition ) is { } prey && (prey.WorldPosition - WorldPosition).WithZ( 0 ) is { Length: > 1 } way ) WorldRotation = Rotation.LookAt( way );
	}

	void StartRising()
	{
		_rose = true;
		_risen = _rise.Duration;
		if ( Movement.IsValid() ) Movement.Stop();
	}

	/// <summary>Dirt flies up, and keeps falling off its back for a while.</summary>
	void Dig()
	{
		if ( !_hull.IsValid() ) _hull = GetComponentInChildren<CapsuleCollider>( true );
		// Nobody should bump into someone who is still in the ground
		if ( _hull.IsValid() && !_fallen ) _hull.Enabled = !IsInGround;
		if ( !_ready || Dying || _shownClip != Clip || !IsClipOf( Rises ) ) return;

		if ( _digs == 0 )
		{
			_digs++;
			EffectSystem.Play( Scene, DirtBurst, WorldPosition + Vector3.Up * Game.Random.Float( 5, 10 ) );
			Host?.Sounds?.PlayAt( DugUp, WorldPosition );
		}
		if ( _digs == 1 && _clipTime >= BillowDelay )
		{
			_digs++;
			EffectSystem.Play( Scene, DirtBillow, WorldPosition + new Vector3( Game.Random.Float( 5, 10 ), Game.Random.Float( 5, 10 ), Game.Random.Float( 5, 10 ) ) );
		}
		if ( _digs < 2 || _clipTime > DustTime || _clipTime < BillowDelay + (_digs - 1) * DustStep ) return;
		_digs++;
		if ( !Renderer.TryGetBoneTransform( DustBone, out var back ) || back.Position.z < WorldPosition.z ) return;
		EffectSystem.PlayOn( Scene, DustFall, () => Renderer.IsValid() && Renderer.TryGetBoneTransform( DustBone, out var place ) ? place.WithRotation( Rotation.Identity ) : null );
	}

	/// <summary>How to die right now, or null when it's out already.</summary>
	ZombieClip DieInGround()
	{
		if ( !IsRising ) return null;
		var deaths = !_rose || _clipTime < _rise.OutAt ? BuriedDeaths : RisingDeaths;
		return deaths.Count > 0 ? Game.Random.FromList( deaths ) : null;
	}

	bool StaysBuried => IsClipOf( BuriedDeaths ) || IsClipOf( RisingDeaths ) && !(Renderer.TryGetBoneTransform( "j_mainroot", out var hips ) && hips.Position.z - WorldPosition.z > Buried);
}
