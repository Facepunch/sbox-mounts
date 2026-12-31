using Sandbox.Npcs;

namespace WorldAtWar;

// The flamethrower, which runs until it's too hot, and the lights on the Wunderwaffe
public sealed partial class Gun
{
	/// <summary>How often the flamethrower does something.</summary>
	const float StreamStep = 0.1f;
	const float MostHeat = 100;

	[Sync] bool IsStreaming { get; set; }

	TimeSince _sinceStream;
	bool _streams, _overheated;
	SoundHandle _streamLoop;
	TimeUntil _nextFlash, _nextRail, _calm;
	float _heat;

	/// <summary>How hot it is, up to 1.</summary>
	internal float Heat => _heat / MostHeat;
	internal override bool IsRunning => IsStreaming;
	internal override bool HasClip => Kind is { Overheats: false };

	void Run( GunKind kind )
	{
		PrimaryDelay = StreamStep;
		SetNextPrimaryFire( StreamStep );
		_sinceStream = 0;
		IsStreaming = true;
		_heat += kind.Weapon.HeatRate * StreamStep;
		if ( _heat >= MostHeat )
		{
			(_heat, _overheated) = (MostHeat, true);
			IsStreaming = false;
			Sounds?.PlayFlat( "weap_flamethrower_cooldown" );
		}
		var aim = AimRay;
		Blow( aim.Position, aim.Forward );
		Kick( kind );
	}

	/// <summary>Burn everyone in front.</summary>
	[Rpc.Host( NetFlags.OwnerOnly )]
	void Blow( Vector3 from, Vector3 direction )
	{
		if ( Kind is not { Overheats: true } kind || direction.IsNearlyZero() ) return;
		direction = direction.Normal;
		float amount = kind.Weapon.Damage * StreamStep / MathF.Max( StreamStep, kind.Weapon.FireTime );
		var reached = new HashSet<IDamageable>();
		foreach ( var zombie in Scene.GetAllComponents<WarZombie>().Where( x => x.CanSuffer ).ToArray() )
		{
			var way = zombie.Middle - from;
			float far = way.Dot( direction );
			if ( far < 0 || far > FlameStream.Reach || (way - direction * far).Length > MathX.Lerp( 24, FlameStream.Width, far / FlameStream.Reach ) ) continue;
			if ( Scene.Trace.Ray( from, zombie.Middle ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip" ).Run().Hit ) continue;
			reached.Add( zombie );
			Scorch( zombie, zombie.Middle );
			zombie.Burn( Attacker, GameObject );
		}
		// And whatever else is in the middle of it
		var hit = BulletTrace( new Ray( from, direction ), FlameStream.Reach, 8 ).Run();
		if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is { } other && other is not WarZombie && reached.Add( other ) ) Scorch( other, hit.HitPosition );

		void Scorch( IDamageable victim, Vector3 at )
		{
			var damage = new DamageInfo { Damage = amount, Attacker = Attacker, Weapon = GameObject, Origin = from, Position = at };
			damage.Tags.Add( "burn" );
			victim.OnDamage( damage );
		}
	}

	Transform? MuzzleNow => this.IsValid() && (IsFirstPerson ? ViewModel : WorldModel) is { IsValid: true } model && model.GetComponentInChildren<BaseWeaponModel>()?.MuzzleGameObject is { IsValid: true } muzzle ? muzzle.WorldTransform.WithScale( 1 ) : null;

	/// <summary>Cool down, and show and play what goes on for as long as the trigger is held.</summary>
	void TendSpecial()
	{
		if ( Kind is not { Special: not Special.None } kind ) return;
		if ( IsLocal && kind.Overheats )
		{
			if ( _sinceStream > StreamStep * 2 || !IsHeld ) IsStreaming = false;
			if ( !IsStreaming && _heat > 0 ) _heat = MathF.Max( 0, _heat - kind.Weapon.CoolRate * Time.Delta );
			if ( _heat <= kind.Weapon.HeatEnd ) _overheated = false;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( kind.Overheats ) ShowStream( kind );
		else if ( kind.Special == Special.Tesla && IsFirstPerson ) ShowRail( kind );
	}

	void ShowStream( GunKind kind )
	{
		if ( _streams != IsStreaming )
		{
			_streams = IsStreaming;
			_streamLoop?.Stop( 0.15f );
			_streamLoop = null;
			// Others have quieter ones
			var other = IsLocal ? "" : "_3p";
			if ( _streams )
			{
				if ( IsLocal ) Sounds?.PlayFlat( "weap_flamethrower_start" );
				else Sounds?.Play( "weap_flamethrower_start_3p", GameObject, Vector3.Zero );
				_streamLoop = IsLocal ? Sounds?.StartFlat( "weap_flamethrower_fireloop" ) : Sounds?.Play( $"weap_flamethrower_fireloop{other}", GameObject, Vector3.Zero );
				View?.Run();
				EffectSystem.PlayOn( Scene, FlameStream.Effect, () => IsStreaming ? StreamPlace() : null );
				if ( Networking.IsHost && Owner.IsValid() ) Scene.GetSystem<NpcSystem>()?.EmitStimulus( StimulusKinds.Gunshot, Owner.WorldPosition, Owner.GameObject, radius: 1500f, lifetime: 1.5f );
			}
			else if ( !_overheated ) Sounds?.Play( $"weap_flamethrower_cooldown{other}", GameObject, Vector3.Zero );
		}
		// Like the flash of a shot, it is made to come again and again
		if ( !_streams || !_nextFlash || MuzzleNow is null ) return;
		_nextFlash = MathF.Max( kind.Weapon.FireTime, StreamStep );
		EffectSystem.PlayOn( Scene, IsFirstPerson ? kind.Weapon.ViewFlash : kind.Weapon.WorldFlash, () => this.IsValid() && IsStreaming ? MuzzleNow : null );
	}

	/// <summary>From the muzzle to where the holder looks.</summary>
	Transform? StreamPlace()
	{
		if ( MuzzleNow is not { } muzzle || !Owner.IsValid() ) return null;
		var eye = Owner.EyeTransform;
		return muzzle.WithRotation( Rotation.LookAt( eye.Position + eye.Forward * FlameStream.Reach - muzzle.Position ) );
	}

	/// <summary>Sparks along the Wunderwaffe, every now and then.</summary>
	void ShowRail( GunKind kind )
	{
		if ( !_nextRail ) return;
		_nextRail = Game.Random.Float( 8, 12 );
		if ( IsAiming || Clip1 <= 0 || !_calm || View is not { IsLit: true } || IsReloading ) return;
		EffectSystem.PlayOn( Scene, $"maps/zombie/fx_zombie_tesla_rail_view{(kind.Upgraded ? "_ug" : "")}", () => this.IsValid() ? MuzzleNow : null );
		Sounds?.PlayFlat( "tesla_effects" );
	}

	/// <summary>The Wunderwaffe likes to kill many at once, and says so.</summary>
	[Rpc.Owner( NetFlags.HostOnly )]
	internal async void Rejoice()
	{
		_calm = 2;
		await GameTask.DelaySeconds( 0.5f );
		if ( this.IsValid() ) Sounds?.PlayFlat( "tesla_happy" );
	}

	void StopSpecial()
	{
		if ( IsLocal ) IsStreaming = false;
		_streams = false;
		_streamLoop?.Stop( 0.1f );
		_streamLoop = null;
	}

	/// <summary>How hot the flamethrower is, under the middle of the screen.</summary>
	void DrawHeat( Painter painter )
	{
		if ( Heat <= 0 || Kind is not { Overheats: true } ) return;
		var screen = painter.Bounds;
		float width = screen.Height * 0.12f, height = screen.Height * 0.008f, left = (screen.Width - width) / 2, top = screen.Height * 0.56f;
		painter.Fill = Color.Black.WithAlpha( 0.5f );
		painter.Rect( new Rect( left, top, width, height ) );
		painter.Fill = _overheated ? Color.Red : Color.Lerp( Color.White, Color.Orange, Heat );
		painter.Rect( new Rect( left, top, width * Heat, height ) );
	}
}
