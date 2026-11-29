using CreationEngine.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace CreationEngine;

/// <summary>
/// Builds the prefab that an actor is spawned from.
/// </summary>
public sealed class ActorPrefab( LoadOrder plugins, ActorForm actor, RaceForm race, ActorClips clips, string skeletonPath, string modelPath ) : ResourceLoader<CreationMount>
{
	const float HealthPerLevel = 5;
	const float MinRadius = 8, MaxRadius = 40, MaxHeight = 200;

	/// <summary>Some reach much further than they ever hit, as the game goes by what their weapons touch.</summary>
	const float MaxReach = 100;

	PrefabFile prefab;

	protected override object Load()
	{
		var modelName = $"mount://{Host.Ident}/{modelPath}.vmdl";
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", actor.Name )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelName )
			.WithMetadata( "PreviewSequence", ActorClips.NameOf( clips.Idle ) );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			Build( new GameObject( true, actor.Name ), Model.Load( modelName ) );
		}
		return prefab = builder.Create();
	}

	void Build( GameObject root, Model model )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "npc", "removable" );
		float scale = actor.Height * race.Heights[actor.IsFemale ? 1 : 0];

		var visuals = new GameObject( root, true, "Model" );
		visuals.LocalScale = scale > 0 ? scale : 1;
		var renderer = visuals.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var hitboxes = visuals.AddComponent<ModelHitboxes>();
		hitboxes.Renderer = renderer;
		hitboxes.Target = root;

		// Models are often in a pose that they'd never stand in.
		var extents = new NifSkeleton( new NifFile( Host.ReadFile( skeletonPath ) ) ).Extents is { } known ? known * 2 * Units.Scale : model.Bounds.Size;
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

		var (walk, run) = plugins.ReadSpeeds( race );
		if ( !race.IsImmobile )
		{
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			agent.Acceleration = 2000;
			var navigation = root.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = walk * Units.Scale;
			navigation.RunSpeed = run * Units.Scale;
		}

		bool hostile = plugins.IsHostile( actor );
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
		npc.Health = npc.MaxHealth = Math.Max( race.Health + actor.HealthOffset + (actor.Level - 1) * HealthPerLevel, 1 );
		npc.EyeHeight = height * 0.9f;
		npc.Faction = hostile ? Factions.Monster : Factions.Citizen;
		npc.Cowardly = actor.Confidence == 0;
		npc.Skittish = !hostile && npc.Cowardly && race.Skeletons[0]?.Contains( "/character/" ) != true;
		npc.Damage = Math.Max( race.UnarmedDamage, 1 );
		npc.Reach = Math.Min( race.UnarmedReach * Units.Scale, MaxReach ) + radius;
		npc.IdleClip = ActorClips.NameOf( clips.Idle );
		npc.WalkClip = ActorClips.NameOf( clips.Walk );
		npc.RunClip = ActorClips.NameOf( clips.Run );
		npc.RunThreshold = (walk + run) / 2 * Units.Scale;
		npc.TurnLeftClip = ActorClips.NameOf( clips.TurnLeft );
		npc.TurnRightClip = clips.TurnRight is null ? ActorClips.ReverseOf( clips.TurnLeft ) : ActorClips.NameOf( clips.TurnRight );
		npc.TurnLeftSpeed = TurnSpeed( clips.TurnLeft );
		npc.TurnRightSpeed = TurnSpeed( clips.TurnRight ?? clips.TurnLeft );
		npc.AttackClips = clips.Attacks.Select( ActorClips.NameOf ).ToList();
		npc.AttackTimes = clips.Attacks.Select( x => HkxAnimation.ReadDuration( Host.ReadFile( x ) ) ).ToList();
	}

	/// <summary>How many degrees a second an animation turns by.</summary>
	float TurnSpeed( string path ) => path is not null && HkxAnimation.ReadDuration( Host.ReadFile( path ) ) is > 0 and var duration ? ActorClips.TurnAngle( path ) / duration : 0;

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
