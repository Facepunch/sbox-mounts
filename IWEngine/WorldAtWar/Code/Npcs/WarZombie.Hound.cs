namespace WorldAtWar;

// Hellhounds: half of them burn, and burst when they die
public sealed partial class WarZombie
{
	const string FireTrail = "maps/zombie/fx_zombie_dog_fire_trail", AshTrail = "maps/zombie/fx_zombie_dog_ash_trail", HoundEyes = "maps/zombie/fx_zombie_dog_eyes", HoundBurst = "maps/zombie/fx_zombie_dog_explosion";
	const string FireHum = "dog_trail_fire", AshHum = "dog_trail_fire_breath", CloseBy = "zdog_close";
	/// <summary>How long the others lie there.</summary>
	const float HoundRests = 4;
	/// <summary>Those who are followed hear it, unless it's this close.</summary>
	const float BehindRange = 100, BehindGap = 0.25f, BehindFarthest = 900;

	/// <summary>The effect has its glow this far away from where it's played, a little less than it says so that it's not inside the head.</summary>
	static Vector3 GlowOffset => new( 5.5f, -0.4f, 3 );

	[Sync( SyncFlags.FromHost )] bool Burns { get; set; }

	/// <summary>Whoever this one was sent after.</summary>
	GameObject _quarry;
	float _ownHealth;
	bool _haunts;
	TimeUntil _nextBehind;

	/// <summary>Be one of the hounds of a round.</summary>
	internal void Join( int round, GameObject quarry, float health )
	{
		(_quarry, _ownHealth) = (quarry, health);
		Join( round, 1, false );
	}

	/// <summary>Who to go after: its own player, as long as there's something to bite.</summary>
	GameObject FindPrey() => IsLiveTarget( _quarry ) && ZombiesMode.Current is { } mode && mode.IsFairGame( _quarry ) ? _quarry : ZombiesMode.Current?.Prey( WorldPosition );

	/// <summary>Fire, smoke and glowing eyes, on every machine.</summary>
	void Haunt()
	{
		if ( !IsHound || Application.IsDedicatedServer || Dying ) return;
		if ( !_haunts )
		{
			if ( _poses <= PosesToShow ) return;
			_haunts = true;
			EffectSystem.PlayOn( Scene, Burns ? FireTrail : AshTrail, () => this.IsValid() && !Dying ? WorldTransform.WithScale( 1 ) : null );
			foreach ( var eye in new[] { "j_eyeball_le", "j_eyeball_ri" } ) EffectSystem.PlayOn( Scene, HoundEyes, () => this.IsValid() && !Dying ? PlaceOf( eye )?.ToWorld( new Transform( -GlowOffset ) ) : null );
			Play( CloseBy, Mouth );
		}
		// Only those who can't see it
		if ( !_nextBehind || Scene.Camera is not { } camera ) return;
		_nextBehind = BehindGap;
		var way = (WorldPosition - camera.WorldPosition).WithZ( 0 );
		if ( way.Length is > BehindRange and < BehindFarthest && Vector3.Dot( way, camera.WorldRotation.Forward ) < 0 && !(_behind.IsValid() && _behind.IsPlaying) ) _behind = Play( CloseBy, Mouth );
	}

	SoundHandle _behind;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BurstApart()
	{
		if ( Application.IsDedicatedServer ) return;
		LetGo();
		EffectSystem.Play( Scene, HoundBurst, WorldPosition );
		if ( Library is { } library ) library.PlayAt( "zombie_dog_death", WorldPosition );
	}
}
