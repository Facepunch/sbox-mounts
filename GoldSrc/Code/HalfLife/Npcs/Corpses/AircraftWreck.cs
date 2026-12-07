using GoldSrc.Maps;
using Sandbox.Npcs.Layers;

namespace GoldSrc.HalfLife;

[Hide]
public sealed class AircraftWreck : Component
{
	[Property] public string DebrisModel { get; set; }
	[Property] public bool LeavesWreckage { get; set; }
	string _mount, _crashSample;
	string _crashTarget;
	MapState _map;
	Vector3 _velocity;
	Angles _spin;
	TimeUntil _timeout, _nextFire;
	bool _campaign;
	static readonly BBox CampaignHull = new( new Vector3( -32, -32, -64 ), new Vector3( 32, 32, 0 ) );

	internal static GameObject Spawn( Aircraft source )
	{
		var go = new GameObject( false, $"{source.GameObject.Name} Wreck" );
		go.Tags.Add( "ragdoll", "removable" );
		go.WorldTransform = source.WorldTransform;
		var model = go.AddComponent<ModelRenderer>();
		model.Model = source.Renderer.Model;
		model.BodyGroups = source.Renderer.BodyGroups;
		var wreck = go.AddComponent<AircraftWreck>();
		wreck.DebrisModel = source.DebrisModel;
		wreck.LeavesWreckage = source is Apache;
		wreck._mount = source.Definition.Mount;
		wreck._crashSample = source.CrashSample;
		wreck._velocity = source.Animation.MoveVelocity;
		wreck._spin = new Angles( Game.Random.Float( -20, 20 ), 0, Game.Random.Float( -50, 50 ) );
		wreck._timeout = 4;
		if ( source is ConditionZeroDeletedScenes.CampaignGunship gunship )
		{
			wreck._campaign = true;
			wreck._timeout = gunship.ShortCrash ? 4 : 15;
			wreck._nextFire = 0.1f;
			wreck._velocity = (source.Movement as FlyingLayer)?.Velocity ?? wreck._velocity;
			go.WorldRotation = source.Renderer.WorldRotation;
			if ( gunship.UsesFlightAttitude && source.Movement is ConditionZeroDeletedScenes.GunshipFlightLayer flight )
				wreck._spin = new Angles( -flight.TurnRate.pitch, flight.TurnRate.yaw, flight.TurnRate.roll );
		}
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		return go;
	}

	internal void SetCrashTarget( MapState map, string target )
	{
		_map = map;
		_crashTarget = target;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		_velocity += Scene.PhysicsWorld.Gravity * (0.3f * Time.Delta);
		var end = WorldPosition + _velocity * Time.Delta;
		var sweep = _campaign ? Scene.Trace.Box( CampaignHull, WorldPosition, end ) : Scene.Trace.Ray( WorldPosition, end ).Size( 40 );
		var trace = sweep.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "ragdoll", "npc", "player", "playercontroller", "trigger" ).Run();
		WorldPosition = trace.EndPosition;
		WorldRotation = _campaign
			? Rotation.From( WorldRotation.Angles() + _spin * Time.Delta )
			: WorldRotation * Rotation.From( _spin * Time.Delta );
		if ( trace.Hit || _timeout <= 0 )
		{
			if ( LeavesWreckage && trace.Hit && trace.Normal.z > 0.7f ) SmokingWreckage.SpawnCrash( trace.HitPosition );
			Explode();
			return;
		}
		if ( _nextFire <= 0 )
		{
			_nextFire = 0.2f;
			Fireball( _mount, WorldPosition + Vector3.Random * 60, 48 );
		}
	}

	void Explode()
	{
		var origin = _campaign ? WorldPosition : WorldPosition + Vector3.Up * 8;
		Fireball( _mount, origin, 192 );
		if ( _crashSample is { } sample && Sandbox.Mounting.Directory.Get( _mount ) is GameMount mount )
			mount.NpcAudio.Emit( sample, origin, attenuation: 0.3f );
		Blast.DamageInRadius( GameObject, GameObject, origin, 300, 750, "blast" );
		ScatterDebris( _mount, origin, DebrisModel );
		if ( _map.IsValid() && !string.IsNullOrEmpty( _crashTarget ) )
		{
			var relay = GameObject.AddComponent<Relay>();
			relay.Map = _map;
			relay.FireOnce = true;
			relay.OnTrigger = _map.BuildOutput( _crashTarget );
			relay.Trigger( GameObject );
		}
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Fireball( string mountIdent, Vector3 position, float size )
	{
		if ( Sandbox.Mounting.Directory.Get( mountIdent ) is not GameMount mount || mount.GetIndexedSprite( "fexplo" ) is not { } sprite ) return;
		var go = new GameObject( false, "Aircraft explosion" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = position;
		var renderer = go.AddComponent<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Size = size;
		renderer.Additive = true;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.6f;
		go.Enabled = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ScatterDebris( string mountIdent, Vector3 position, string name )
	{
		if ( Sandbox.Mounting.Directory.Get( mountIdent ) is not GameMount mount ) return;
		var relativePath = $"models/{name}.mdl";
		var path = mount is HalfLifeMount ? $"valve/{relativePath}" : mount.FindMountPath( relativePath );
		if ( path is null ) return;
		var model = Model.Load( $"mount://{mountIdent}/{path}.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		for ( int i = 0; i < 8; ++i )
		{
			var go = new GameObject( false, "Aircraft debris" );
			go.NetworkMode = NetworkMode.Never;
			go.Tags.Add( "debris" );
			go.WorldPosition = position + Vector3.Random * 48 + Vector3.Up * 32;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			foreach ( var part in model.Parts.All )
				if ( part.Choices.Count > 1 ) renderer.SetBodyGroup( part.Name, Game.Random.Int( 0, part.Choices.Count - 1 ) );
			go.AddComponent<BoxCollider>().Scale = new Vector3( 8, 8, 8 );
			var body = go.AddComponent<Rigidbody>();
			go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 5;
			go.Enabled = true;
			body.Velocity = Vector3.Random * 180 + Vector3.Up * 250;
			body.AngularVelocity = Vector3.Random * 4;
		}
	}
}
