namespace Source1.Bgt;

public sealed class LullabySheepWeapon : ThrownWeapon
{
	[Property] public float Range { get; set; }
	protected override Projectile.Kinds Kind => Projectile.Kinds.BgtSheep;
	protected override string Replacement => "mount://bgt/entities/weapons/sleep_sheep_detonator.prefab";

	protected override bool TryRelease( GameObject attacker )
	{
		var eyes = Owner.EyeTransform;
		var ahead = eyes.Position + eyes.Rotation.Forward * Range;
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( attacker ).WithoutTags( "trigger" );
		var hit = trace.Ray( eyes.Position, ahead ).Run();
		if ( !hit.Hit ) hit = trace.Ray( ahead, ahead + Vector3.Down * Range ).Run();
		if ( !hit.Hit || hit.Normal.z < 0.7f ) return false;

		var rotation = Rotation.FromYaw( eyes.Rotation.Angles().yaw );
		var model = Model.Load( $"mount://bgt/{Projectile.ModelFor( Kind )}.vmdl" );
		if ( !model.IsValid() ) return false;
		var bounds = model.Bounds.Transform( new Transform( Vector3.Zero, rotation ) );
		var position = hit.EndPosition + Vector3.Up * (1 - bounds.Mins.z);
		if ( Scene.Trace.Ray( position, position ).Size( bounds ).WithoutTags( "trigger" ).Run().StartedSolid ) return false;
		return Projectile.Launch( this, attacker, Kind, position, Vector3.Zero, 0, Radius, rotation: rotation ).IsValid();
	}
}

public sealed class SheepRemote : Detonator
{
	protected override void ActivateDevices()
	{
		foreach ( var sheep in Scene.GetAllComponents<LullabySheep>().Where( s => s.Attacker == AttackInstigator ) )
			sheep.Activate();
	}
}

[WeaponProjectile( Projectile.Kinds.BgtSheep, Model = "models/weapons/w_models/w_sheep.mdl" )]
public sealed class LullabySheep : ThrownProjectile
{
	const float SongDuration = 10;
	[Sync( SyncFlags.FromHost )] TimeUntil? SongEnds { get; set; }
	bool _playing;

	internal void Activate()
	{
		if ( SongEnds.HasValue ) return;
		SongEnds = (TimeUntil)SongDuration;
		foreach ( var actor in Scene.GetAllComponents<Character>() )
			if ( actor.Health > 0 && CanHear( actor.GameObject, actor.EyePosition ) )
				actor.Restrain( asleep: true, duration: SongDuration );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( CanHear( player.GameObject, player.EyePosition ) ) Sleep( player.GameObject );
	}

	bool CanHear( GameObject target, Vector3 eyes )
	{
		if ( WorldPosition.Distance( target.WorldPosition ) > Radius ) return false;
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 4, eyes ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger" ).Run();
		return !hit.Hit;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && SongEnds is { } end && end <= 0 ) GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || _playing || SongEnds is not { } end || end <= 0 ) return;
		_playing = true;
		MountedEffects.Attach( "musical_notes", GameObject, "bgt" );
		if ( Sounds.Sound( "Weapon_SleepSheep.Lullaby", "bgt" ) is { } sound && GameObject.PlaySound( sound ) is { } handle )
			handle.Time = (SongDuration - (float)end).Clamp( 0, SongDuration );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Sleep( GameObject target )
	{
		if ( target.IsValid() && target.GetComponent<PlayerController>() is { IsProxy: false } )
			target.GetOrAddComponent<SleepingPlayer>().SleepFor( SongDuration );
	}
}

[Hide]
public sealed class SleepingPlayer : Component, PlayerController.IEvents
{
	TimeUntil _wake;
	System.IDisposable _input;
	internal void SleepFor( float duration ) => _wake = duration;

	protected override void OnEnabled() => _input = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, Sleep,
		nameof( SleepingPlayer ), "Sleeping player movement" );

	void Sleep()
	{
		if ( _wake <= 0 ) { Destroy(); return; }
		Input.AnalogMove = Vector3.Zero;
		Input.Clear( "jump" );
		Input.Clear( "attack1" );
		Input.Clear( "attack2" );
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles angles ) { if ( _wake > 0 ) angles = default; }
	protected override void OnDisabled() => _input?.Dispose();
}
