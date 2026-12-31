using System;
using Sandbox.Npcs.Layers;

namespace EvolutionEngine;

/// <summary>Builds a spawnable enemy with the model of another loader.</summary>
internal sealed class NpcPrefabLoader( NpcDefinition definition, NpcModelLoader modelLoader ) : ResourceLoader<WarframeMount>
{
	/// <summary>In inches per second squared.</summary>
	const float Acceleration = 1200;
	/// <summary>Some of the game's enemies outrun everything that a Sandbox player can do.</summary>
	const float FastestRun = 340;

	PrefabFile _prefab;

	protected override async Task<object> LoadAsync()
	{
		if ( await modelLoader.GetOrCreate() is not Model { IsError: false } model || modelLoader.Info is not { } info )
			throw new InvalidDataException( $"{Path}: could not build the model" );
		var title = Host.FindText( info.Blueprint.NameTag ) ?? definition.FallbackTitle;
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", WarframeNpcs.ModelPath( Host, definition ) )
			.WithMetadata( "PreviewSequence", "combat" );
		using ( builder.Scope() )
		{
			// Keep gameplay callbacks dormant while assembling the prefab.
			Game.ActiveScene.Enabled = false;
			Build( new GameObject( true, definition.Id ), model, info, title );
		}
		return _prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab" );
	}

	void Build( GameObject root, Model model, NpcModelInfo info, string title )
	{
		root.Tags.Add( "npc", "removable" );
		root.NetworkMode = NetworkMode.Object;
		float radius = Math.Clamp( info.Height * 0.22f, 7, 20 );
		float height = Math.Max( info.Height, radius * 2 + 1 );

		var visuals = new GameObject( root, true, "model" );
		var renderer = visuals.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var hitboxes = visuals.AddComponent<ModelHitboxes>();
		hitboxes.Target = root;
		hitboxes.Renderer = renderer;

		var hull = new GameObject( root, true, "collider" );
		// Bullets pass this and hit the hitboxes.
		hull.Tags.Add( "playercontroller" );
		var collider = hull.AddComponent<CapsuleCollider>();
		collider.Radius = radius;
		collider.Start = Vector3.Up * radius;
		collider.End = Vector3.Up * (height - radius);

		var body = root.AddComponent<Rigidbody>();
		body.MotionEnabled = false;
		body.EnableImpactDamage = false;
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };
		var agent = root.AddComponent<NavMeshAgent>();
		agent.Radius = radius;
		agent.Height = height;
		// The default takes seconds to reach a running speed, and a lunge would be over before it gets anywhere.
		agent.Acceleration = Acceleration;
		var navigation = root.AddComponent<NavigationLayer>();
		navigation.MovementMode = NavigationLayer.MovementModes.Kinematic;
		navigation.WalkSpeed = info.Speeds["walk"];
		navigation.RunSpeed = Math.Min( info.Speeds["run"], FastestRun );
		var animation = root.AddComponent<AnimationLayer>();
		// Footsteps come from events in the citizen's animations.
		animation.EnableFootstepSounds = false;
		var senses = root.AddComponent<SensesLayer>();
		senses.FieldOfView = 200;
		senses.SightRange = 2048;
		senses.HearingRange = 1200;
		root.AddComponent<SpeechLayer>();

		var npc = root.AddComponent<WarframeNpc>();
		npc.DisplayName = title;
		npc.Renderer = renderer;
		npc.Animation = animation;
		npc.EyeHeight = info.EyeHeight;
		npc.Health = npc.MaxHealth = info.Blueprint.Health ?? NpcBlueprint.DefaultHealth;
		npc.Side = definition.Side;
		npc.EnemyId = definition.Id;
		npc.AvatarPath = info.Blueprint.Avatar;
		npc.WeaponPath = info.Blueprint.Weapon?.Path;
		npc.WalkClipSpeed = info.Speeds["walk"];
		npc.RunClipSpeed = info.Speeds["run"];
		npc.AttackDurations = definition.Attacks.Select( ( _, i ) => info.Durations[$"attack{i}"] ).ToList();
		npc.AttackSpeeds = definition.Attacks.Select( ( _, i ) => info.Speeds[$"attack{i}"] ).ToList();
		npc.DeathDurations = definition.Deaths.Select( ( _, i ) => info.Durations[$"death{i}"] ).ToList();
		npc.IsMelee = definition.IsMelee;
		npc.HitTime = definition.HitTime;
		npc.ShotTime = definition.ShotTime;
		npc.Bursts = definition.Bursts;
		npc.Reach = definition.Reach * ModelLoader.InchesPerMeter;
		if ( info.Blueprint.Weapon is not { } weapon ) return;
		npc.Damage = weapon.Damage;
		npc.Pellets = weapon.Pellets;
		npc.FireRate = weapon.FireRate;
		npc.Spread = weapon.Spread;
		npc.BurstTime = new Vector2( weapon.Burst.Min, weapon.Burst.Max );
		npc.PauseTime = new Vector2( weapon.Pause.Min, weapon.Pause.Max );
		npc.PreferredRange = new Vector2( weapon.Range.Min, weapon.Range.Max ) * ModelLoader.InchesPerMeter;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
