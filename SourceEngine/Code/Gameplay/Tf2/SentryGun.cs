using System;
using Sandbox.Npcs;
using Sandbox.ModelEditor.Nodes;

namespace Source1.Tf2;

[Title( "Engineer Sentry Gun" )]
[Category( "Team Fortress 2" )]
public sealed partial class SentryGun : Component, Component.IDamageable, Component.IPressable
{
	public enum BuildingState { Constructing, Upgrading, Searching, Attacking }

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 1;
	public float MaxHealth => Level switch { 1 => 150, 2 => 180, _ => 216 };
	public Vector3 EyePosition => WorldTransform.PointToWorld( Vector3.Up * (Level switch { 1 => 32, 2 => 40, _ => 46 }) );
	[Property] public bool Blue { get; set; }
	[Sync( SyncFlags.FromHost )] public int Level { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public BuildingState State { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int UpgradeMetal { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Shells { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Rockets { get; private set; }
	bool Building => State is BuildingState.Constructing or BuildingState.Upgrading;
	int ShellCapacity => Level == 1 ? 150 : 200;
	TimeUntil _nextService, _assisted, _nextRequest;
	readonly AnimationPlayer _animation = new() { UseBlendGrids = true };
	Model _animatedModel;
	int _modelLevel, _damageStage;
	bool _assemblyModel;
	GameObject _smoke;
	SourceModelSequenceData.Event[] _assemblyEvents = [];
	int _nextAssemblyEvent;
	bool _firstSample;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var blue in new[] { false, true } )
			yield return new( "tf2", EntityKind.Building, blue ? "sentrygun_blu" : "sentrygun", $"Sentry Gun ({(blue ? "BLU" : "RED")})", "models/buildables/sentry1.mdl", "idle_off" )
			{
				ModelPath = "models/buildables/sentry1_heavy.mdl",
				Build = p =>
				{
					p.Root.NetworkMode = NetworkMode.Object;
					p.AddModel( p.Root, bones: true );
					var sentry = p.Root.AddComponent<SentryGun>();
					sentry.Blue = blue;
					sentry.Renderer = p.Renderer;
					var box = p.Root.AddComponent<BoxCollider>();
					box.Center = Vector3.Up * 33;
					box.Scale = new Vector3( 40, 40, 66 );
				}
			};
	}

	internal Disposition DispositionOf( GameObject actor )
	{
		if ( !actor.IsValid() ) return Disposition.Neutral;
		if ( actor.GetComponentInParent<SentryGun>() is { } building )
			return building.Blue == Blue ? Disposition.Friendly : Disposition.Hostile;
		var faction = actor.GetComponentInParent<BaseNpc>()?.Faction;
		if ( actor.GetComponentInParent<PlayerController>().IsValid() ) faction = Factions.Player;
		return faction switch
		{
			Factions.Enemy => Blue ? Disposition.Friendly : Disposition.Hostile,
			Factions.Player or Factions.Ally or Factions.Citizen => Blue ? Disposition.Hostile : Disposition.Friendly,
			Factions.Monster => Disposition.Hostile,
			_ => Disposition.Neutral
		};
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Health <= 0 || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ) return;
		if ( DispositionOf( damage.Attacker ) == Disposition.Friendly ) return;
		Health = Math.Max( 0, Health - damage.Damage );
		if ( Health > 0 ) return;
		ShowDestruction( WorldPosition );
		foreach ( var piece in Renderer.Model?.GetData<ModelBreakPiece[]>() ?? [] )
		{
			var model = Model.Load( piece.Model );
			if ( !model.IsValid() || model.IsError ) continue;
			var go = new GameObject( false, "Sentry debris" ) { WorldTransform = WorldTransform };
			go.Tags.Add( "debris" );
			var gib = go.AddComponent<Gib>();
			gib.Model = model;
			gib.MaterialGroup = Renderer.MaterialGroup;
			gib.FadeTime = 30;
			go.Enabled = true;
			if ( go.GetComponent<Rigidbody>() is { } body )
				body.Velocity = new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( 0.75f, 1.25f ) ).Normal * Game.Random.Float( 100, 450 );
			go.NetworkSpawn();
		}
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost ) Think();
		if ( Networking.IsHost && Building )
		{
			var duration = State == BuildingState.Upgrading ? 1.5f : 10f;
			var step = Math.Min( 1 - Progress, Time.Delta * (_assisted > 0 && Level == 1 ? 2 : 1) / duration );
			Progress += step;
			if ( State == BuildingState.Constructing ) Health = Math.Min( MaxHealth, Health + step * (MaxHealth - 1) );
			if ( Progress >= 1 )
			{
				if ( State == BuildingState.Constructing ) Health = MathF.Round( Health, 3 );
				State = BuildingState.Searching;
				Shells = ShellCapacity;
				if ( Level == 3 ) Rockets = 20;
				PlaySound( "Building_Sentrygun.Built" );
			}
		}
		if ( Networking.IsHost ) AdvanceAim();
		Animate();
	}

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		if ( _modelLevel != Level || _assemblyModel != Building )
		{
			_modelLevel = Level;
			_assemblyModel = Building;
			_animation.Dispose();
			var loader = Renderer.GetComponent<MountedModel>();
			var path = $"models/buildables/sentry{Level}{(Building ? "_heavy" : "")}.mdl";
			if ( loader.ModelPath != path ) loader.ChangeModel( path );
		}
		var model = Renderer.Model;
		if ( !Renderer.Enabled || !model.IsValid() ) return;
		var clip = Level == 1 ? "build" : "upgrade";
		if ( _animatedModel != model )
		{
			_animatedModel = model;
			_damageStage = -1;
			_nextAssemblyEvent = 0;
			_firstSample = true;
			_assemblyEvents = Building ? ModelSequences.Of( model ).Get( clip )?.Events.OrderBy( e => e.Cycle ).ToArray() ?? [] : [];
			Renderer.MaterialGroup = model.GetMaterialGroupName( Blue ? 1 : 0 );
			_animation.Dispose();
			_animation.Gestures = ["fire", "fire_empty"];
			_animation.TimeControlledOverlay = "assembly";
			var layers = new Dictionary<string, IReadOnlyList<string>>();
			if ( Building ) layers["assembly"] = [clip];
			else if ( Level == 3 ) layers["rockets"] = ["fire_rocket"];
			_animation.OverlayLayers = layers;
		}
		if ( !_animation.Ensure( Renderer, [("idle_off", true), ("aim_nat", true)], "idle_off" ) ) return;
		if ( Building )
		{
			_animation.SampleOverlay( clip, Progress );
			while ( _nextAssemblyEvent < _assemblyEvents.Length && _assemblyEvents[_nextAssemblyEvent].Cycle <= Progress )
				ApplyAssemblyEvent( _assemblyEvents[_nextAssemblyEvent++] );
			_firstSample = false;
		}
		_animation.SetPoseParameter( "aim_yaw", -Aim.yaw );
		_animation.SetPoseParameter( "aim_pitch", -Aim.pitch );
		_animation.Tick();
		if ( !Application.IsDedicatedServer ) UpdateDamageEffect();
	}

	void ApplyAssemblyEvent( SourceModelSequenceData.Event evt )
	{
		// Restore bodygroups through the current cycle on join. Only newly crossed events make sound.
		switch ( evt.Name )
		{
			case "AE_CL_ENABLE_BODYGROUP":
			case "AE_CL_DISABLE_BODYGROUP":
				Renderer.SetBodyGroup( evt.Options, evt.Name == "AE_CL_ENABLE_BODYGROUP" ? 1 : 0 );
				break;
			case "AE_CL_BODYGROUP_SET_VALUE":
				if ( evt.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is [var group, var value] && int.TryParse( value, out var index ) )
					Renderer.SetBodyGroup( group, index );
				break;
			default:
				if ( !_firstSample && !Application.IsDedicatedServer && Sounds.IsSoundEvent( evt ) && Sounds.Sound( evt.Options, "tf2" ) is { } sound )
					GameObject.PlaySound( sound );
				break;
		}
	}

	void UpdateDamageEffect()
	{
		var stage = Building ? 0 : (Health / MaxHealth) switch { < 0.25f => 4, < 0.45f => 3, < 0.65f => 2, < 0.85f => 1, _ => 0 };
		if ( stage == _damageStage ) return;
		_damageStage = stage;
		if ( _smoke.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _smoke );
		if ( stage > 0 && Renderer.GetAttachmentObject( Level == 3 ? "sentrydamage" : "build_point_0" ) is { } attachment )
			_smoke = MountedEffects.Attach( $"sentrydamage_{stage}", attachment, "tf2" );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Blue ? null : new IPressable.Tooltip(
		Building ? $"Building level {Level} ({Progress:P0})" : Health < MaxHealth ? $"Repair sentry ({Health:0}/{MaxHealth})"
		: Level < 3 ? $"Upgrade sentry ({UpgradeMetal}/200)" : $"Resupply sentry ({Shells}/{ShellCapacity} shells, {Rockets}/20 rockets)", "build", null );

	bool IPressable.CanPress( IPressable.Event e ) => !Blue;
	bool IPressable.Press( IPressable.Event e ) => Service( e );
	bool IPressable.Pressing( IPressable.Event e ) => Service( e );

	bool Service( IPressable.Event e )
	{
		if ( _nextRequest <= 0 )
		{
			_nextRequest = 0.1f;
			RequestService( e.Source.GameObject );
		}
		return true;
	}

	[Rpc.Host]
	void RequestService( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Blue || _nextService > 0 || State == BuildingState.Upgrading ) return;
		if ( Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		var point = WorldPosition + Vector3.Up * 32;
		if ( player.EyeTransform.Position.Distance( point ) > 96 ) return;
		var trace = Scene.Trace.Ray( player.EyeTransform.Position, point ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit && !trace.GameObject.IsDescendant( GameObject ) && trace.GameObject != GameObject ) return;
		_nextService = 0.8f;
		var contact = trace.EndPosition;
		if ( State == BuildingState.Constructing )
		{
			ServiceEffect( contact, true, null );
			_assisted = 1;
			return;
		}
		string particle = null;
		if ( Health < MaxHealth )
		{
			Health = Math.Min( MaxHealth, Health + 100 );
			particle = "nutsnbolts_repair";
		}
		else if ( Level < 3 )
		{
			particle = "nutsnbolts_upgrade";
			UpgradeMetal += 25;
			if ( UpgradeMetal == 200 )
			{
				Level++;
				Health = MaxHealth;
				UpgradeMetal = 0;
				Progress = 0;
				State = BuildingState.Upgrading;
				ServiceEffect( contact, true, particle );
				return;
			}
		}
		ServiceEffect( contact, particle is not null || Shells < ShellCapacity || (Level == 3 && Rockets < 20), particle );
		Shells = Math.Min( ShellCapacity, Shells + 40 );
		if ( Level == 3 ) Rockets = Math.Min( 20, Rockets + 8 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ServiceEffect( Vector3 contact, bool useful, string particle )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( particle is not null ) MountedEffects.Spawn( particle, new Transform( contact ), "tf2" );
		var name = useful ? "Weapon_Wrench.HitBuilding_Success" : "Weapon_Wrench.HitBuilding_Failure";
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, contact );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, WorldPosition );
	}

	protected override void OnDestroy()
	{
		_animation.Dispose();
		base.OnDestroy();
	}
}
