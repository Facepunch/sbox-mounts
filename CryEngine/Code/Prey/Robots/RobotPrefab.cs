using System;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Prey;

/// <summary>A robot to spawn. Its model comes in once it's there, so that spawning one doesn't hold up the game.</summary>
internal sealed class RobotPrefab : ResourceLoader<PreyGameMount>
{
	readonly RobotKind kind;

	public RobotPrefab( RobotKind kind )
	{
		this.kind = kind;
		// The sandbox's spawn menu sorts a mount's prefabs by tag
		Tags.Add( "npc" );
	}

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", "Robots" ).WithMetadata( "PreviewModel", Host.ModelUri( kind ) );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();
			Create( kind );
		}
		return builder.Create();
	}

	/// <summary>Puts one together in the active scene.</summary>
	internal static GameObject Create( RobotKind kind, Transform? where = null )
	{
		const float metre = Space.Metre;
		float height = kind.Height * metre;
		// Off until it's all there: some parts look for others as they come on
		var root = new GameObject( false, kind.Title ) { NetworkMode = NetworkMode.Object };
		root.Tags.Add( "npc", "removable" );
		if ( where is { } at )
			root.WorldTransform = at;

		var renderer = new GameObject( root, true, "Model" ) { LocalPosition = Vector3.Up * kind.Lift * metre }.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = true;

		var body = root.AddComponent<Rigidbody>();
		body.MassOverride = kind.Mass;
		var senses = root.AddComponent<SensesLayer>();
		senses.HearingRange = 700;
		Robot npc;

		if ( kind.IsTurret )
		{
			// Wide at the foot and heavy down there, so that it takes something to knock it over
			var foot = root.AddComponent<BoxCollider>();
			foot.Center = new Vector3( 1, 0, 11 );
			foot.Scale = new Vector3( 38, 21, 22 );
			var head = root.AddComponent<BoxCollider>();
			head.Center = new Vector3( 4, 0, 36 );
			head.Scale = new Vector3( 22, 13, 28 );
			head.Enabled = false;
			body.OverrideMassCenter = true;
			body.MassCenterOverride = new Vector3( 1, 0, 9 );
			body.AngularDamping = 0.6f;
			senses.SightRange = kind.Farthest * metre;
			senses.FieldOfView = 190;
			npc = root.AddComponent<RobotTurret>();
			((RobotTurret)npc).Head = head;
			npc.EyeHeight = 1.1f * metre;
		}
		else
		{
			var hull = root.AddComponent<BoxCollider>();
			hull.Center = new Vector3( 4, 0, height * 0.5f );
			hull.Scale = new Vector3( 32, 18, height );
			// The engine leaves one that hovers sliding on for good, once anything has pushed it
			body.LinearDamping = 3;
			body.AngularDamping = 2;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };
			var flying = root.AddComponent<FlyingLayer>();
			flying.WalkSpeed = kind.WalkSpeed * metre;
			flying.RunSpeed = kind.RunSpeed * metre;
			flying.TurnSpeed = kind.Turn;
			flying.HoverHeight = kind.Hover * metre;
			flying.Acceleration = kind.RunSpeed * metre * 2;
			senses.SightRange = 1800;
			npc = root.AddComponent<RobotOperator>();
			npc.EyeHeight = (kind.Lift + 0.6f) * metre;
		}

		root.AddComponent<AnimationLayer>().EnableFootstepSounds = false;
		npc.KindId = kind.Id;
		npc.Renderer = renderer;
		npc.DisplayName = kind.Title;
		npc.Faction = kind.Side switch { RobotSide.Friend => Factions.Ally, RobotSide.Foe => Factions.Enemy, _ => Factions.Monster };
		npc.MaxHealth = npc.Health = kind.Health;
		root.Enabled = true;
		return root;
	}
}
