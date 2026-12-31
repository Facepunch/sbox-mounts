using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace IWEngine.ModernWarfare2;

/// <summary>Puts one of the game's soldiers in the spawn menu, who fights by himself.</summary>
sealed class SoldierPrefab( SoldierKind who, string gun ) : ResourceLoader<GameMount>
{
	const float Radius = 14, Height = 70;
	PrefabFile _prefab;

	/// <summary>Everyone gets a gun that goes with what they are good at.</summary>
	public static void Register( MountContext context, GameMount host )
	{
		foreach ( var who in host.Soldiers )
		{
			var gun = GunKind.Choices.Where( x => host.GetGun( x ) is not null && SoldierKind.Fitting( host.Soldiers.Where( y => y.Set == who.Set ).ToArray(), host.GetGun( x ) ) == who ).ToArray();
			int number = Array.IndexOf( host.Soldiers, who );
			if ( gun.Length == 0 ) gun = GunKind.Choices.Where( x => host.GetGun( x ) is not null ).ToArray();
			if ( gun.Length == 0 ) return;
			var loader = new SoldierPrefab( who, gun[number % gun.Length] );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, PathOf( who.Id ), loader );
		}
	}

	static string PathOf( string id ) => $"entities/npcs/{id}.prefab";
	public static string FullPathOf( string id ) => $"mount://{GameMount.Id}/{PathOf( id )}";

	// The model isn't loaded here, as that would hold up the game: soldiers load their own when they spawn
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", who.Title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", who.ModelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, who.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "npc", "removable" );

			var turn = new GameObject( root, true, "Turn" );
			var visual = new GameObject( turn, true, "Model" );
			// Hidden until it has a model, as empty renderers show a white box
			var renderer = visual.AddComponent<SkinnedModelRenderer>( false );
			renderer.UseAnimGraph = true;
			var hitboxes = visual.AddComponent<ModelHitboxes>();
			hitboxes.Renderer = renderer;
			hitboxes.Target = root;

			var hull = new GameObject( root, true, "Collider" );
			// Bullets go past this and hit the body itself
			hull.Tags.Add( "playercontroller" );
			var capsule = hull.AddComponent<CapsuleCollider>();
			capsule.Radius = Radius;
			capsule.Start = Vector3.Up * Radius;
			capsule.End = Vector3.Up * (Height - Radius);

			var body = root.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.EnableImpactDamage = false;
			body.CollisionEventsEnabled = true;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = Radius;
			agent.Height = Height;
			agent.Acceleration = 1500;
			root.AddComponent<NavigationLayer>().MovementMode = NavigationLayer.MovementModes.Kinematic;

			var senses = root.AddComponent<SensesLayer>();
			senses.SightRange = 4500;
			senses.HearingRange = 1500;
			var animation = root.AddComponent<AnimationLayer>();
			animation.EnableFootstepSounds = false;
			animation.TurnsBody = false;

			var npc = root.AddComponent<EnemySoldier>();
			npc.DisplayName = who.Title;
			npc.Faction = who.Team == Team.Axis ? Factions.Enemy : Factions.Ally;
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.Turn = turn;
			npc.Look = who.Id;
			npc.GunName = gun;
			npc.Health = 100;
			npc.EyeHeight = 60;
		}
		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
