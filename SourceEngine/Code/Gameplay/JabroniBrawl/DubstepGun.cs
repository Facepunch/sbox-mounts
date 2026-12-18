using System;

namespace Source1.JabroniBrawl;

public sealed class DubstepGun : Weapon
{
	const float PulseInterval = 0.3f;
	const float PulseRange = 256;
	const float MinimumDot = 30f / 180f;
	const float MinimumDamage = 8;
	const float MaximumDamage = 25;
	const string TrackManifest = "scripts/dubstep_music.txt";

	[Sync( SyncFlags.FromHost )] public bool Playing { get; private set; }
	[Sync( SyncFlags.FromHost )] public string Track { get; private set; }

	VmtNode _tracks;
	TimeUntil _nextPulse;
	bool _wasPlaying;
	string _playingTrack;
	SoundHandle _music;
	GameObject _weaponEffect;

	public DubstepGun()
	{
		UsesAmmo = false;
		PrimaryDelay = PulseInterval;
		PrimaryAutomatic = true;
		PunchPitch = PunchYaw = new( -2.5f, 2.5f );
	}

	internal override float ScriptCycleTime( float cycle ) => PulseInterval;
	internal override bool UseDefaultMuzzleFlash => false;
	internal override string SelectIdleClip( WeaponClips clips ) => Playing ? "fire" : null;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Pulse();

	protected override void OnControl()
	{
		base.OnControl();
		if ( Playing && !Input.Down( "attack1" ) ) RequestStop();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Pulse()
	{
		if ( !IsActive || IsDeploying || _nextPulse > 0 || !Attacker.IsValid() ) return;
		_nextPulse = PulseInterval;
		if ( !Playing )
		{
			Track = PickTrack();
			Playing = true;
		}

		var aim = AimRay;
		DamageInFront( aim );
		ShowPulse( aim.Position, aim.Forward );
	}

	string PickTrack()
	{
		if ( _tracks is null && ContentMount?.TryOpenContentFile( TrackManifest, out var stream ) == true )
		{
			using var reader = new System.IO.StreamReader( stream );
			_tracks = ScriptManifest.Parse( reader.ReadToEnd(), TrackManifest, message => Log.Trace( message ) ).FirstOrDefault( node => node.IsBlock );
		}

		var rare = Game.Random.Float( 0, 1 ) <= 0.01f;
		var choices = (rare ? _tracks?.GetBlock( "rare" ) : null) ?? _tracks?.GetBlock( "normal" );
		var names = choices?.Children.Where( node => !node.IsBlock && !string.IsNullOrWhiteSpace( node.Value ) )
			.Select( node => node.Value ).ToArray();
		return names is { Length: > 0 } ? Game.Random.FromArray( names ) : null;
	}

	void DamageInFront( Ray aim )
	{
		var victims = new HashSet<Component>();
		foreach ( var collider in Scene.FindInPhysics( new Sphere( aim.Position, PulseRange ) ) )
		{
			if ( collider.GetComponentInParent<IDamageable>() is not Component { IsValid: true } victim
				|| victim.GameObject == Attacker || !victims.Add( victim ) || victim is not IDamageable { Health: > 0 } ) continue;

			var point = Npcs.CapturePoint( victim.GameObject );
			var offset = point - aim.Position;
			var distance = offset.Length;
			if ( distance > PulseRange || aim.Forward.Dot( offset.WithZ( 0 ).Normal ) <= MinimumDot ) continue;

			var hit = Scene.Trace.Ray( aim.Position, point ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
				.WithoutTags( "projectile", "trigger" ).UseHitboxes().Run();
			if ( hit.StartedSolid || !hit.Hit || hit.GameObject?.GetComponentInParent<IDamageable>() != victim as IDamageable ) continue;

			var damage = float.Lerp( MaximumDamage, MinimumDamage, distance / PulseRange );
			ShootBullet( hit, damage, 10000, Attacker, GameObject, ["sonic"], hitboxTags: false );
			if ( victim.IsValid() && victim.GetComponent<PlayerController>() is { } player )
				ShakeVictim( player.GameObject );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowPulse( Vector3 origin, Vector3 forward )
	{
		TimeSinceShoot = 0;
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "jb_weapon_dubstep_center", new Transform( origin, Rotation.LookAt( forward ) ), Mount.GameId );
		if ( Owner is { IsProxy: false } ) KickView();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShakeVictim( GameObject victim )
	{
		if ( victim?.GetComponent<PlayerController>() is { IsValid: true, IsProxy: false } player )
			player.Scene.Camera?.AddShake( 3, 0.2f, 0.4f );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;

		var playing = Playing && IsActive;
		if ( _wasPlaying != playing )
		{
			_wasPlaying = playing;
			(WeaponModel as SourceViewModel)?.OnAlternateAttack( playing ? "firestart" : "fireend", muzzleFlash: false );
		}

		var track = playing ? Track : null;
		if ( _playingTrack != track )
		{
			_music?.Stop();
			_playingTrack = track;
			_music = PlayTrack( track );
		}

		if ( playing && !_weaponEffect.IsValid() && WeaponModel is { IsValid: true } model )
		{
			var parent = model.MuzzleGameObject.IsValid() ? model.MuzzleGameObject : model.GameObject;
			_weaponEffect = MountedEffects.Attach( "jb_weapon_dubstep_weapon", parent, Mount.GameId );
		}
		else if ( !playing && _weaponEffect.IsValid() )
		{
			_weaponEffect.Destroy();
			_weaponEffect = null;
		}
	}

	SoundHandle PlayTrack( string track )
	{
		if ( string.IsNullOrWhiteSpace( track ) ) return null;
		if ( Sounds.Sound( track, Mount.GameId ) is { } sound ) return GameObject.PlaySound( sound );
		if ( !track.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase )
			|| ContentMount?.LoadContentSound( "sound/" + track.TrimStart( '/' ) ) is not { } wave ) return null;
		var handle = Sound.PlayFile( wave );
		if ( !handle.IsValid() ) return null;
		handle.Parent = GameObject;
		handle.FollowParent = true;
		handle.LocalTransform = global::Transform.Zero;
		return handle;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestStop() => StopPlaying();

	void StopPlaying()
	{
		Playing = false;
		Track = null;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) StopPlaying();
		ClearPresentation();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		ClearPresentation();
		base.OnDestroy();
	}

	void ClearPresentation()
	{
		_music?.Stop();
		_music = null;
		_playingTrack = null;
		_weaponEffect?.Destroy();
		_weaponEffect = null;
		_wasPlaying = false;
	}
}
