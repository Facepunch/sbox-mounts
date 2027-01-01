using System;
using System.Threading.Tasks;
using System.Text.Json.Nodes;

namespace GoldSrc.Maps;

public sealed partial class MapState : Component.IDamageable.IEvents
{
	private CheckpointLoader Checkpoints => GetComponentInParent<CheckpointLoader>();
	private bool _loading;
	private int _savingTrigger = -1;
	private string _transitionSnapshot;
	internal static bool SoloCampaign => Networking.IsHost && Connection.All.Count <= 1 && !Application.IsDedicatedServer;

	internal static Component.IDamageable PlayerVitals( PlayerController player ) =>
		player.Components.GetAll<Component.IDamageable>().FirstOrDefault( x => x.MaxHealth > 0 );

	private PlayerController LocalPlayer() =>
		Scene.GetAllComponents<PlayerController>().FirstOrDefault( player => !player.IsProxy && player.Network.Owner == Connection.Local )
		?? Scene.GetAllComponents<PlayerController>().FirstOrDefault( player => !player.IsProxy && player.Network.Owner is null );

	internal bool HasStarted { get; private set; }

	protected override void OnStart()
	{
		HasStarted = true;
		if ( Networking.IsHost && !Scene.IsEditor && GetComponentInParent<MapInstance>() is {} map )
			map.GameObject.GetOrAddComponent<CheckpointLoader>();
	}

	private sealed class SavedEntity
	{
		public Transform Transform { get; set; }
		public bool ColliderEnabled { get; set; } = true;
		public Vector3? PushVelocity { get; set; }
		public float? Health { get; set; }
		public JsonNode Script { get; set; }
		public int? Count { get; set; }
		public float? CounterValue { get; set; }
		public float? ConveyorSpeed { get; set; }
		public float? SpriteFrame { get; set; }
		public bool? EffectEnabled { get; set; }
		public BeamEffect.SavedBeam Beam { get; set; }
		public bool? BrushOn { get; set; }
		public bool Running { get; set; }
		public float Elapsed { get; set; }
		public int EventIndex { get; set; }
		public bool[] Inputs { get; set; }
		public MomentaryDoor.SavedDoor Door { get; set; }
		public MomentaryRotButton.SavedButton Wheel { get; set; }
		public RotatingBrush.SavedRotation Rotation { get; set; }
		public BrushMover.SavedMove Move { get; set; }
		public MonsterMaker.SavedMaker Maker { get; set; }
		public PlatformBrush.SavedPlatform Platform { get; set; }
		public TrackTrain.SavedTrain Train { get; set; }
		public PathNode.SavedPath Path { get; set; }
	}

	private sealed record SavedActor( JsonObject Object, float Health, JsonNode Script );

	private sealed class Snapshot
	{
		public string Map { get; set; }
		public Dictionary<int, SavedEntity> Entities { get; set; } = [];
		public List<SavedActor> IncomingActors { get; set; } = [];
		public List<DelayedUse.Saved> PendingUses { get; set; }
		public Dictionary<string, int> Globals { get; set; } = [];
		public Dictionary<int, string> LightPatterns { get; set; } = [];
		public Vector3 Position { get; set; }
		public Vector3 Velocity { get; set; }
		public Angles Eyes { get; set; }
	}

	// Sandbox exposes the running save system's Save and Load methods in its type library.
	internal GameObjectSystem SaveSystem()
	{
		GameObjectSystem system = null;
		var type = TypeLibrary.GetType( "Sandbox.SaveSystem" );
		Scene.RunEvent<ISceneLoadingEvents>( listener =>
		{
			if ( listener is GameObjectSystem candidate && TypeLibrary.GetType( candidate.GetType() ) == type ) system = candidate;
		} );
		return system;
	}

	internal bool SaveCheckpoint( AutoSave trigger )
	{
		if ( !SoloCampaign || SaveSystem() is not {} system ) return false;
		var name = CampaignMapPath.Split( '/' ).Last();
		var path = $"goldsrc/checkpoints/{name}.sav";
		var checkpoints = GetComponentInParent<MapInstance>().GameObject.GetOrAddComponent<CheckpointLoader>();
		_savingTrigger = trigger.EntityIndex;
		try
		{
			var result = TypeLibrary.GetType( system.GetType() ).GetMethod( "Save" ).InvokeWithReturn<bool>( system, [path] );
			if ( result ) checkpoints.CheckpointPath = path;
			return result;
		}
		finally { _savingTrigger = -1; }
	}

	internal bool SaveTransition( out string snapshot )
	{
		snapshot = CaptureCheckpoint();
		if ( snapshot is null || SaveSystem() is not { } system ) return false;
		_transitionSnapshot = snapshot;
		try
		{
			var saved = TypeLibrary.GetType( system.GetType() ).GetMethod( "Save" ).InvokeWithReturn<bool>( system, [CampaignTransition.RecoveryPath] );
			if ( saved && Checkpoints is { } checkpoints ) checkpoints.CheckpointPath ??= CampaignTransition.RecoveryPath;
			return saved;
		}
		finally { _transitionSnapshot = null; }
	}

	internal bool LoadCheckpoint()
	{
		if ( !SoloCampaign ) return false;
		if ( _loading ) return true;
		if ( Checkpoints?.CheckpointPath is not { } path || !FileSystem.Data.FileExists( path ) || SaveSystem() is not {} system ) return false;
		_loading = true;
		_ = RestoreScene( system, path );
		return true;
	}

	private async Task RestoreScene( GameObjectSystem system, string path )
	{
		try
		{
			if ( !await TypeLibrary.GetType( system.GetType() ).GetMethod( "Load" ).InvokeWithReturn<Task<bool>>( system, [path] ) )
				Log.Trace( $"Could not load checkpoint {path}" );
		}
		finally { _loading = false; }
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && death.Victim.GetComponent<PlayerController>( true ) is { IsProxy: false } ) LoadCheckpoint();
	}

	internal string CaptureCheckpoint( HashSet<Monster> departing = null )
	{
		if ( _transitionSnapshot is not null ) return _transitionSnapshot;
		if ( !Networking.IsHost ) return null;
		var player = LocalPlayer();
		if ( !player.IsValid() ) return null;
		var data = new Snapshot
		{
			Map = CampaignMapPath,
			PendingUses = [],
			Position = player.WorldPosition,
			Eyes = player.EyeAngles,
			Velocity = player.Body.Velocity
		};
		foreach ( var pair in Globals ) data.Globals[pair.Key] = pair.Value;
		if ( GetComponent<LightStyles>() is { } styles )
			foreach ( var (style, pattern) in styles.Patterns )
				if ( style >= 32 ) data.LightPatterns[style] = pattern;
		foreach ( var entity in Entities )
		{
			if ( !entity.IsValid() || entity.GameObject.IsDestroyed ) continue;
			if ( entity is DelayedUse pending && pending.Capture() is { } use ) data.PendingUses.Add( use );
			if ( entity is Monster actorToSave && (departing?.Contains( actorToSave ) == true || (actorToSave.Npc.IsValid() && actorToSave.Npc.Health <= 0)) ) continue;
			if ( entity is Monster { FromPreviousMap: true } incoming && incoming.Npc.IsValid() )
				data.IncomingActors.Add( new( incoming.GameObject.Serialize(), incoming.Npc.Health, incoming.Npc.CaptureCheckpoint() ) );
			if ( entity.EntityIndex < 0 || entity.EntityIndex == _savingTrigger ) continue;
			var entry = new SavedEntity { Transform = entity.WorldTransform, ColliderEnabled = entity.GetComponent<Collider>( true )?.Enabled ?? true };
			if ( entity.GetComponent<PushableBrush>() is not null ) entry.PushVelocity = entity.GetComponent<Rigidbody>().Velocity;
			data.Entities[entity.EntityIndex] = entry;
			switch ( entity )
			{
				case ToggleBrush wall: entry.ColliderEnabled = wall.Visible; break;
				case WallBrush { Conveyor: true } belt: entry.ConveyorSpeed = belt.Speed; break;
				case WallBrush wall when wall.Appearance.IsValid(): entry.BrushOn = wall.Appearance.Frame != 0; break;
				case ButtonTarget button: entry.BrushOn = button.IsOn; break;
				case AmbientSound ambient when !ambient.OneShot: entry.EffectEnabled = ambient.IsPlaying; break;
				case SparkEffect spark: entry.EffectEnabled = spark.IsOn; break;
				case BeamEffect beam: entry.Beam = beam.CaptureBeam(); break;
				case Light light: entry.Running = light.IsOn; break;
				case SpriteEffect sprite: entry.SpriteFrame = sprite.CurrentFrame; entry.Running = sprite.IsOn; break;
				case IRemainingCount counter: entry.Count = counter.Remaining; break;
				case GameCounter counter: entry.CounterValue = counter.Count; break;
				case Monster actor when actor.Npc.IsValid():
					entry.Health = actor.Npc.Health;
					entry.Script = actor.Npc.CaptureCheckpoint();
					break;
				case MonsterMaker maker: entry.Maker = maker.CaptureMaker(); break;
				case RotatingBrush fan: entry.Rotation = fan.CaptureRotation(); break;
				case MomentaryDoor door: entry.Door = door.CaptureDoor(); break;
				case MomentaryRotButton button: entry.Wheel = button.CaptureButton(); break;
				case BrushMover mover: entry.Move = mover.CaptureMove(); break;
				case PlatformBrush platform when platform is not TrackChange: entry.Platform = platform.CapturePlatform(); break;
				case TrackTrain train: entry.Train = train.CaptureTrain(); break;
				case PathNode node: entry.Path = node.CapturePath(); break;
				case MultiSource source: entry.Inputs = source.InputStates; break;
				case MultiManager manager:
					entry.Running = manager.Running;
					entry.Elapsed = Time.Now - manager.StartTime;
					entry.EventIndex = manager.EventIndex;
					break;
			}
		}
		return Json.Serialize( data );
	}

	internal void RestoreCheckpoint( string filename, string json, HashSet<int> returningActors = null )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( json ) ) return;
		var data = Json.Deserialize<Snapshot>( json );
		if ( data?.Map != CampaignMapPath ) return;
		if ( filename?.StartsWith( "goldsrc/checkpoints/", StringComparison.Ordinal ) == true && Checkpoints is { } checkpoints )
			checkpoints.CheckpointPath = filename;
		if ( returningActors is null )
		{
			Globals.Clear();
			foreach ( var pair in data.Globals ) SetGlobal( pair.Key, pair.Value );
		}
		if ( GetComponent<LightStyles>() is { } styles )
			foreach ( var (style, pattern) in data.LightPatterns ) styles.SetStyle( style, pattern );
		var player = LocalPlayer();
		foreach ( var saved in data.IncomingActors )
		{
			var go = new GameObject( false ) { Parent = GameObject };
			SceneUtility.MakeIdGuidsUnique( saved.Object );
			go.Deserialize( saved.Object );
			var actor = go.GetComponent<Monster>( true );
			if ( !actor.IsValid() || !actor.Npc.IsValid() )
			{
				Log.Trace( $"Could not restore transferred actor '{go.Name}' from {filename}" );
				go.Destroy();
				continue;
			}
			actor.Map = this;
			Entities.Add( actor );
			actor.Npc.Health = saved.Health;
			actor.Npc.RestoreCheckpoint( saved.Script, this, player );
		}
		foreach ( var entity in Entities.ToArray() )
		{
			if ( !entity.IsValid() || entity.EntityIndex < 0 || returningActors?.Contains( entity.EntityIndex ) == true ) continue;
			if ( !data.Entities.TryGetValue( entity.EntityIndex, out var entry ) ) { entity.Kill(); continue; }
			if ( entity.GetComponent<PushableBrush>() is not null )
			{
				entity.WorldTransform = entry.Transform;
				entity.GetComponent<Rigidbody>().Velocity = entry.PushVelocity ?? Vector3.Zero;
				entity.Transform.ClearInterpolation();
			}
			var collider = entity.GetComponent<Collider>( true );
			// A keyframed brush must appear at its saved pose without sweeping through its riders.
			if ( collider is { Static: false } && !collider.Rigidbody.IsValid() && entity.WorldTransform != entry.Transform )
				collider.Enabled = false;
			switch ( entity )
			{
				case AmbientSound ambient when entry.EffectEnabled is bool playing: ambient.RestorePlayback( playing ); break;
				case SparkEffect spark when entry.EffectEnabled is bool enabled && spark.IsOn != enabled: spark.Trigger(); break;
				case BeamEffect beam when entry.Beam is { } savedBeam: beam.RestoreBeam( savedBeam ); break;
				case Light light when data.LightPatterns.ContainsKey( light.Style ): light.IsOn = entry.Running; break;
				case SpriteEffect sprite when entry.SpriteFrame is float frame: sprite.RestorePlayback( entry.Running, frame ); break;
				case IRemainingCount counter when entry.Count.HasValue: counter.Remaining = entry.Count.Value; break;
				case WallBrush { Conveyor: true } belt when entry.ConveyorSpeed is float speed: belt.SetConveyorSpeed( speed ); break;
				case WallBrush wallBrush when entry.BrushOn is bool wallOn && wallBrush.Appearance.IsValid(): wallBrush.Appearance.Frame = wallOn ? 1 : 0; break;
				case ButtonTarget button when entry.BrushOn is bool buttonOn: button.SetOn( buttonOn ); break;
				case GameCounter counter when entry.CounterValue.HasValue: counter.Count = entry.CounterValue.Value; break;
				case Monster actor when actor.Npc.IsValid() && entry.Health.HasValue:
					actor.Npc.Health = entry.Health.Value;
					actor.WorldTransform = entry.Transform;
					if ( entry.Script is {} script ) actor.Npc.RestoreCheckpoint( script, this, player );
					break;
				case MonsterMaker maker when entry.Maker is not null: maker.RestoreMaker( entry.Maker ); break;
				case MonsterMaker maker when entry.Count.HasValue: maker.Count = entry.Count.Value; break;
				case RotatingBrush fan when entry.Rotation is { } rotation: fan.RestoreRotation( rotation ); break;
				case MomentaryDoor door: door.RestoreDoor( entry.Transform.Position, entry.Door ); break;
				case MomentaryRotButton button when entry.Wheel is not null: button.RestoreButton( entry.Wheel ); break;
				case BrushMover mover when entry.Move is not null: mover.RestoreMove( entry.Move ); break;
				case PlatformBrush platform when entry.Platform is not null: platform.RestorePlatform( entry.Transform.Position, entry.Platform ); break;
				case TrackTrain train when entry.Train is not null: train.RestoreTrain( entry.Transform, entry.Train ); break;
				case PathNode node when entry.Path is not null: node.RestorePath( entry.Path ); break;
				case MultiSource source when entry.Inputs is not null: source.InputStates = entry.Inputs; source.Initialized = true; break;
				case MultiManager manager:
					manager.Running = entry.Running;
					manager.StartTime = Time.Now - entry.Elapsed;
					manager.EventIndex = entry.EventIndex;
					break;
			}
			if ( entity is ToggleBrush wall ) wall.SetVisible( entry.ColliderEnabled );
			else if ( collider.IsValid() ) collider.Enabled = entry.ColliderEnabled;
		}
		if ( data.PendingUses is { } pendingUses )
		{
			foreach ( var pending in Entities.OfType<DelayedUse>().ToArray() ) pending.Kill();
			foreach ( var use in pendingUses ) DelayedUse.Restore( this, use, player );
		}
		if ( returningActors is not null ) return;
		Checkpoints?.ApplyTrainLocations( this );
		if ( !player.IsValid() ) return;
		player.WorldPosition = data.Position;
		player.EyeAngles = data.Eyes;
		player.Body.Velocity = data.Velocity;
		player.Transform.ClearInterpolation();
	}
}

[Hide]
public sealed class CheckpointLoader : Component
{
	[Property, Hide] public Dictionary<string, string> VisitedMaps { get; set; } = [];
	[Property, Hide] public Dictionary<string, string> TrainMaps { get; set; } = [];
	internal string CheckpointPath { get; set; }
	private string _pending;
	private bool _checkedSave;

	internal void ApplyTrainLocations( MapState map )
	{
		foreach ( var train in map.Entities.OfType<TrackTrain>() )
			if ( train.IsValid() && !string.IsNullOrEmpty( train.GlobalName ) && TrainMaps.TryGetValue( train.GlobalName, out var owner ) )
				train.GameObject.Enabled = owner == map.CampaignMapPath;
	}

	// Map entities are regenerated from the BSP. Save their live state on the persistent map instance.
	[Property, Hide]
	public string MapSnapshot
	{
		get => _pending ?? GetComponentInChildren<MapState>()?.CaptureCheckpoint();
		set { _pending = value; _checkedSave = false; }
	}

	protected override void OnFixedUpdate()
	{
		if ( _checkedSave || !Networking.IsHost || !GetComponent<MapInstance>().IsLoaded ) return;
		var state = GetComponentInChildren<MapState>();
		if ( !state.IsValid() ) return;
		_checkedSave = true;

		// A client's object doesn't get to bring a save
		if ( GameObject.Network.Active && GameObject.Network.CreatorId != Connection.Host?.Id )
		{
			_pending = null;
			return;
		}

		var system = state.SaveSystem();
		var filename = system is null ? null : TypeLibrary.GetPropertyValue( system, "LoadedSavePath" ) as string;
		var snapshot = _pending;
		_pending = null;
		// Older saves stored the snapshot in the Sandbox save metadata.
		if ( snapshot is null && filename is not null )
			snapshot = TypeLibrary.GetType( system.GetType() ).GetMethod( "GetMetadata" )?.InvokeWithReturn<string>( system, ["goldsrc.map", null] );

		state.RestoreCheckpoint( filename, snapshot );
	}
}
