using System;

namespace Source1.Hl2;

[Title( "Headcrab Canister" )]
public sealed class HeadcrabCanister : Component, IMapInput, IMapOutputs
{
	[Flags]
	public enum Options
	{
		QuietImpact = 1, QuietLaunch = 2, Landed = 0x1000, AtOrigin = 0x2000, WaitToOpen = 0x4000,
		WaitToSpawn = 0x8000, NoSmoke = 0x10000, RemoveOnImpact = 0x40000, NoEffects = 0x80000
	}

	[Property] public SkinnedModelRenderer Shell { get; set; }
	[Property] public bool Automatic { get; set; } = true;
	[Property] public Options SpawnFlags { get; set; }
	[Property] public string Headcrab { get; set; } = "headcrab";
	[Property] public int Count { get; set; } = 3;
	[Property] public float FlightTime { get; set; } = 2;
	[Property] public float FlightSpeed { get; set; } = 2000;
	[Property] public float Damage { get; set; } = 100;
	[Property] public float Radius { get; set; } = 200;
	[Property] public float SmokeLifetime { get; set; } = 30;
	[Property] public Doo OnImpacted { get; set; }
	[Property] public Doo OnOpened { get; set; }

	enum Stage { Waiting, Flight, Closed, Opening, Open }
	[Sync( SyncFlags.FromHost )] Stage Phase { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil Impact { get; set; }
	[Sync( SyncFlags.FromHost )] bool Smoking { get; set; }

	static readonly (string, bool)[] Clips = [("idle_closed", true), ("open", false), ("idle_open", true)];
	readonly AnimationPlayer _animation = new();
	GameObject _flight, _smoke;
	SmokeTrail.RocketExhaust _trail;
	TimeUntil _next;
	bool _incoming, _spawning;
	int _released;

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnImpacted = output( "OnImpacted", true );
		OnOpened = output( "OnOpened", true );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"firecanister" => this.Call( nameof( Fire ) ),
		"opencanister" => this.Call( nameof( Open ) ),
		"spawnheadcrabs" => this.Call( nameof( SpawnHeadcrabs ) ),
		"stopsmoke" => this.Call( nameof( StopSmoke ) ),
		_ => null
	};

	protected override void OnStart()
	{
		if ( !Networking.IsHost || Phase != Stage.Waiting ) return;
		if ( Automatic )
		{
			// Sandbox lifts the preview by its bounds. Bury the nose at the drop point.
			var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 1024 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			WorldTransform = new Transform( hit.Hit ? hit.EndPosition : WorldPosition, Rotation.From( -65, WorldRotation.Yaw(), 0 ) );
			Fire();
		}
		else if ( SpawnFlags.HasFlag( Options.Landed ) )
		{
			Phase = SpawnFlags.HasFlag( Options.WaitToOpen ) ? Stage.Closed : Stage.Open;
			Impact = 0;
			Smoking = !SpawnFlags.HasFlag( Options.NoSmoke );
		}
	}

	public void Fire()
	{
		if ( !Networking.IsHost ) return;
		if ( SpawnFlags.HasFlag( Options.Landed ) )
		{
			SpawnHeadcrabs();
			return;
		}
		if ( Phase != Stage.Waiting ) return;
		if ( !Automatic && !SpawnFlags.HasFlag( Options.AtOrigin ) )
		{
			var hit = Scene.Trace.Ray( WorldPosition, WorldPosition - WorldRotation.Forward * 10000 ).IgnoreDynamic().WithoutTags( "trigger" ).Run();
			if ( hit.Hit ) WorldPosition = hit.EndPosition;
		}
		Impact = FlightTime;
		Phase = Stage.Flight;
		if ( !SpawnFlags.HasFlag( Options.QuietLaunch ) ) Play( "LaunchSound" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( string sound )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "HeadcrabCanister." + sound, "hl2" ) is { } cue )
			GameObject.PlaySound( cue );
	}

	void Land()
	{
		if ( !SpawnFlags.HasFlag( Options.QuietImpact ) ) Play( "Explosion" );
		new Explosion
		{
			Source = GameObject, Position = WorldPosition + WorldRotation.Forward * 8, Rotation = WorldRotation,
			Damage = Damage, Radius = Radius, ForceScale = 1.5f, Prefab = MountContent.Prefab( "hl2", "explosion" )
		}.Spawn( playPrefabSound: false, playPrefabParticle: !SpawnFlags.HasFlag( Options.NoEffects ), applyDamage: Damage > 0 && Radius > 0 );

		Phase = Stage.Closed;
		RunDoo( OnImpacted, c => c.SetArgument( "user", GameObject ) );
		if ( SpawnFlags.HasFlag( Options.RemoveOnImpact ) )
		{
			GameObject.Destroy();
			return;
		}
		Play( "AfterLanding" );
		Smoking = !SpawnFlags.HasFlag( Options.NoSmoke );
		if ( !SpawnFlags.HasFlag( Options.WaitToOpen ) ) Open();
	}

	public void Open()
	{
		if ( !Networking.IsHost || Phase != Stage.Closed ) return;
		Phase = Stage.Opening;
		Play( "Open" );
	}

	public void SpawnHeadcrabs()
	{
		if ( !Networking.IsHost || Phase != Stage.Open || _spawning ) return;
		_spawning = true;
		_next = 0;
	}

	public void StopSmoke() => Smoking = false;

	protected override void OnUpdate()
	{
		if ( Phase == Stage.Waiting || !Shell.IsValid() ) return;
		if ( Phase == Stage.Flight )
		{
			if ( Networking.IsHost && Impact <= 0 ) Land();
			else Fly();
			return;
		}

		if ( _flight.IsValid() )
		{
			_flight.Destroy();
			_flight = null;
			_trail = null;
		}
		if ( !Shell.GameObject.Enabled ) Shell.GameObject.Enabled = true;
		if ( Networking.IsHost && Smoking && SmokeLifetime >= 0 && Impact <= -SmokeLifetime ) StopSmoke();
		if ( !_animation.Ensure( Shell, Clips ) ) return;
		if ( !Application.IsDedicatedServer && Smoking && _smoke is null )
			_smoke = SmokeTrail.DamageSmoke( GameObject, Shell.GetAttachment( "smoke", false )?.Position ?? Vector3.Zero, "hl2" );
		if ( !Smoking && _smoke.IsValid() ) _smoke.Destroy();

		var clip = Phase == Stage.Opening ? "open" : Phase == Stage.Open ? "idle_open" : "idle_closed";
		if ( _animation.Current != clip ) _animation.Play( clip );
		_animation.Tick();
		if ( !Networking.IsHost ) return;
		if ( Phase == Stage.Opening && _animation.Finished )
		{
			Phase = Stage.Open;
			RunDoo( OnOpened, c => c.SetArgument( "user", GameObject ) );
			if ( !SpawnFlags.HasFlag( Options.WaitToSpawn ) && !_spawning )
			{
				_spawning = true;
				_next = 3;
			}
		}
		if ( _spawning && _released < Count && _next <= 0 ) Release();
	}

	void Fly()
	{
		if ( Networking.IsHost && !_incoming && Impact <= 1 && !SpawnFlags.HasFlag( Options.QuietImpact ) )
		{
			_incoming = true;
			Play( "IncomingSound" );
		}
		if ( Application.IsDedicatedServer ) return;
		var position = WorldPosition + WorldRotation.Forward * (FlightSpeed * Math.Max( Impact, 0 ));
		var pose = new Transform( position, WorldRotation * Rotation.FromRoll( (FlightTime - Impact) * 90 ) );
		if ( !_flight.IsValid() )
		{
			_flight = new GameObject( GameObject, false, "Incoming" );
			_flight.NetworkMode = NetworkMode.Never;
			_flight.WorldTransform = pose;
			_flight.AddComponent<ModelRenderer>().Model = Model.Load( "mount://hl2/models/props_combine/headcrabcannister01a.mdl.vmdl" );
			_flight.Enabled = true;
			_trail = new( _flight, Vector3.Forward * 64, "hl2" );
		}
		_flight.WorldTransform = pose;
		_trail.Update();
	}

	void Release()
	{
		var prefab = MountContent.Prefab( "hl2", Headcrab );
		if ( prefab is null || GameObject.GetPrefab( prefab.ResourcePath ) is not { } template )
		{
			_spawning = false;
			return;
		}

		var origin = Shell.GetAttachment( "headcrab" )?.Position ?? WorldPosition;
		var bounds = new BBox( new Vector3( -12, -12, 0 ), new Vector3( 12, 12, 16 ) );
		for ( int i = 0; i < 6; i++ )
		{
			var facing = Rotation.FromYaw( WorldRotation.Yaw() + _released * 120 + i * 60 );
			var start = origin + Vector3.Up * 12;
			var exit = start + facing.Forward * 48;
			var trace = Scene.Trace.Box( bounds, start, exit ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( trace.Hit || trace.StartedSolid ) continue;

			var crab = template.Clone( new Transform( exit, facing ) );
			if ( Automatic ) crab.Tags.Add( "removable" );
			crab.NetworkSpawn();
			crab.GetComponent<Leap>()?.ThrowAt( exit + facing.Forward * 128 );
			break;
		}
		_released++;
		_next = Game.Random.Float( 1, 2 );
	}

	protected override void OnDestroy() => _animation.Dispose();
}
