using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace CreationEngine;

/// <summary>
/// What an actor is like, in the game's units.
/// </summary>
public sealed record ActorDescription
{
	public string Name { get; init; }
	public float Scale { get; init; } = 1;

	/// <summary>How much space it takes up while it stands, before it's scaled. Null to go by its model.</summary>
	public Vector3? Size { get; init; }

	public bool CanMove { get; init; } = true;
	public float WalkSpeed { get; init; }
	public float RunSpeed { get; init; }

	/// <summary>Whether it goes for the player on sight.</summary>
	public bool IsHostile { get; init; }

	/// <summary>Whether it runs instead of fighting.</summary>
	public bool IsCowardly { get; init; }

	/// <summary>Whether it keeps away from people.</summary>
	public bool IsSkittish { get; init; }

	public float Health { get; init; }
	public float Damage { get; init; }
	public float Reach { get; init; }

	/// <summary>How it moves and attacks.</summary>
	public CreationMoves Moves { get; init; }

	/// <summary>The path of the prefab of its weapon in the mount, or null if it has none.</summary>
	public string Weapon { get; init; }

	/// <summary>The path of what it shoots in the mount, or null if that's up to its weapon.</summary>
	public string Ammo { get; init; }

	/// <summary>How it moves and attacks with its weapon drawn, or null if that's no different.</summary>
	public CreationMoves ArmedMoves { get; init; }
}

/// <summary>
/// Builds the prefab that an actor is spawned from.
/// </summary>
/// <param name="modelPath">The path of the actor's model in the mount.</param>
public abstract class ActorPrefab( string modelPath ) : ResourceLoader<CreationMount>
{
	const float MinRadius = 8, MaxRadius = 40, MaxHeight = 200;

	/// <summary>Some reach much further than they ever hit, as the game goes by what their weapons touch.</summary>
	const float MaxReach = 100;

	PrefabFile prefab;

	protected abstract ActorDescription Describe();

	protected override object Load()
	{
		var actor = Describe();
		var modelName = $"mount://{Host.Ident}/{modelPath}.vmdl";
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", actor.Name )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelName )
			.WithMetadata( "PreviewSequence", actor.Moves.Idle );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			Build( actor, new GameObject( true, actor.Name ), Model.Load( modelName ) );
		}
		return prefab = builder.Create();
	}

	void Build( ActorDescription actor, GameObject root, Model model )
	{
		root.NetworkMode = NetworkMode.Object;
		float scale = Host.Units.Scale;
		root.Tags.Add( "npc", "removable" );

		var visuals = new GameObject( root, true, "Model" );
		visuals.LocalScale = actor.Scale > 0 ? actor.Scale : 1;
		var renderer = visuals.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var hitboxes = visuals.AddComponent<ModelHitboxes>();
		hitboxes.Renderer = renderer;
		hitboxes.Target = root;

		// Models are often in a pose that they'd never stand in.
		var extents = actor.Size is { } known ? known * scale : model.Bounds.Size;
		extents *= visuals.LocalScale.x;
		float height = Math.Clamp( extents.z, MinRadius * 2, MaxHeight );
		float radius = Math.Clamp( Math.Min( extents.x, extents.y ) / 2, MinRadius, MaxRadius );

		var hull = new GameObject( root, true, "Collider" );
		hull.Tags.Add( "playercontroller" );
		var collider = hull.AddComponent<BoxCollider>();
		collider.Center = Vector3.Up * height / 2;
		collider.Scale = new Vector3( radius * 2, radius * 2, height );

		var body = root.AddComponent<Rigidbody>();
		body.MotionEnabled = false;
		body.AngularDamping = 2;
		body.LinearDamping = 0.5f;
		body.EnableImpactDamage = false;
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };

		if ( actor.CanMove )
		{
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			agent.Acceleration = 2000;
			var navigation = root.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = actor.WalkSpeed * scale;
			navigation.RunSpeed = actor.RunSpeed * scale;
		}

		var senses = root.AddComponent<SensesLayer>();
		senses.FieldOfView = 300;
		senses.HearingRange = 1200;
		senses.SightRange = 2048;
		root.AddComponent<SpeechLayer>();
		var animation = root.AddComponent<AnimationLayer>();
		animation.EnableFootstepSounds = false;

		var npc = root.AddComponent<CreationNpc>();
		npc.Renderer = renderer;
		npc.Animation = animation;
		npc.DisplayName = actor.Name;
		npc.Health = npc.MaxHealth = Math.Max( actor.Health, 1 );
		npc.EyeHeight = height * 0.9f;
		npc.Faction = actor.IsHostile ? Factions.Monster : Factions.Citizen;
		npc.Cowardly = actor.IsCowardly;
		npc.Skittish = actor.IsSkittish;
		npc.Damage = Math.Max( actor.Damage, 1 );
		npc.Reach = Math.Min( actor.Reach * scale, MaxReach ) + radius;
		npc.Moves = actor.Moves;
		npc.ArmedMoves = actor.ArmedMoves;
		npc.RunThreshold = (actor.WalkSpeed + actor.RunSpeed) / 2 * scale;
		if ( actor.Weapon is not null )
			Arm( npc, actor.Weapon, actor.Ammo );
	}

	void Arm( CreationNpc npc, string path, string ammo )
	{
		var prefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{path}" );
		if ( !prefab.IsValid() || prefab.GetComponent<CreationWeapon>( true ) is not { } weapon || npc.Renderer.Model.Bones.GetBone( weapon.HandBone ) is null )
			return;

		// What it carries is attached to these.
		npc.Renderer.CreateBoneObjects = true;
		npc.AddComponent<BaseNpcInventory>();
		npc.Weapon = prefab.Clone( new CloneConfig { Parent = npc.GameObject, Transform = Transform.Zero, StartEnabled = true } ).GetComponent<CreationWeapon>( true );
		if ( ammo is not null && npc.Weapon is CreationRangedWeapon ranged )
			ranged.SelectAmmo( $"mount://{Host.Ident}/{ammo}" );
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
