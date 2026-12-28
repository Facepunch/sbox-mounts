using System;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Prey;

/// <summary>A Typhon to spawn. Its model comes in once it's there, so that spawning one doesn't hold up the game.</summary>
internal sealed class TyphonPrefab : ResourceLoader<PreyGameMount>
{
	readonly TyphonKind kind;

	readonly bool playable;

	public TyphonPrefab( TyphonKind kind, bool playable )
	{
		(this.kind, this.playable) = (kind, playable);
		// The sandbox's spawn menu sorts a mount's prefabs by tag
		Tags.Add( playable ? "item" : "npc" );
	}

	protected override object Load()
	{
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", playable ? $"Play as {kind.Title}" : kind.Title )
			.WithMetadata( "Group", playable ? "Play as a Typhon" : "Typhon" )
			.WithMetadata( "PreviewModel", Host.ModelUri( kind ) );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();
			Create( kind, playable );
		}

		return builder.Create();
	}

	/// <summary>Puts one together in the active scene. It has to be where it's to be before it comes on, or it would walk there from the middle of the map.</summary>
	internal static GameObject Create( TyphonKind kind, bool playable = false, Transform? where = null )
	{
		const float metre = Space.Metre;
		float radius = kind.Radius * metre, height = MathF.Max( kind.Height * metre, radius * 2 );
		// Off until it's all there: some parts look for others as they come on
		var root = new GameObject( false, kind.Title ) { NetworkMode = NetworkMode.Object };
		root.Tags.Add( "npc", "removable" );
		if ( where is { } at )
			root.WorldTransform = at;

		var renderer = new GameObject( root, true, "Model" ) { LocalPosition = Vector3.Up * kind.Lift * metre }.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = true;

		var capsule = root.AddComponent<CapsuleCollider>();
		capsule.Radius = radius;
		capsule.Start = Vector3.Up * radius;
		capsule.End = Vector3.Up * MathF.Max( height - radius, radius + 0.1f );

		var body = root.AddComponent<Rigidbody>();
		body.MassOverride = kind.Mass;
		body.AngularDamping = 2;
		// The engine leaves one that hovers sliding on for good, once anything has pushed it
		body.LinearDamping = kind.Gait == Gait.Hover ? 3 : 0;
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };

		if ( playable )
		{
			body.MotionEnabled = false;
			if ( kind.Gait == Gait.Ground )
			{
				var feet = root.AddComponent<CharacterController>();
				feet.Radius = radius * 0.8f;
				feet.Height = height;
				feet.StepHeight = MathF.Max( 18, height * 0.18f );
				feet.GroundAngle = 50;
				// It would get stuck in whoever it leaps at. Walking goes around them by itself
				feet.IgnoreLayers.Add( "npc" );
				feet.IgnoreLayers.Add( "player" );
			}

			var seat = new GameObject( root, true, "Seat" ).AddComponent<TyphonSeat>();
			seat.AllowWeapons = false;
			seat.PitchRange = new Vector2( -89, 89 );
			seat.YawRange = new Vector2( -1000000, 1000000 );
			seat.TooltipTitle = $"Play as {kind.Title}";
			seat.TooltipIcon = "pets";
			float aside = radius + 45;
			seat.ExitPoints = new[] { new Vector3( -aside, 0, 10 ), new Vector3( 0, aside, 10 ), new Vector3( 0, -aside, 10 ), new Vector3( aside, 0, 10 ) }
				.Select( ( x, i ) => new GameObject( root, true, $"Exit {i + 1}" ) { LocalPosition = x } ).ToArray();
		}
		else switch ( kind.Gait )
		{
			case Gait.Ground:
			{
				var agent = root.AddComponent<NavMeshAgent>();
				agent.Radius = MathF.Min( radius, 40 );
				agent.Height = MathF.Min( height, 120 );
				// Off at once, and still at once
				if ( kind.Darts )
					agent.Acceleration = kind.RunSpeed * metre * 14;
				var walking = root.AddComponent<NavigationLayer>();
				walking.WalkSpeed = kind.WalkSpeed * metre;
				walking.RunSpeed = kind.RunSpeed * metre;
				walking.TurnSpeed = kind.Turn;
				break;
			}

			case Gait.Hover:
			{
				var flying = root.AddComponent<FlyingLayer>();
				flying.WalkSpeed = kind.WalkSpeed * metre;
				flying.RunSpeed = kind.RunSpeed * metre;
				flying.TurnSpeed = kind.Turn;
				flying.HoverHeight = kind.Hover * metre;
				flying.Acceleration = kind.RunSpeed * metre * 1.5f;
				break;
			}

			case Gait.Still:
				body.MotionEnabled = false;
				break;
		}

		if ( !playable )
		{
			var senses = root.AddComponent<SensesLayer>();
			senses.SightRange = 2200;
			senses.HearingRange = 700;
			if ( kind.Gait == Gait.Still )
				senses.FieldOfView = 360;
		}

		root.AddComponent<AnimationLayer>().EnableFootstepSounds = false;

		var npc = root.AddComponent<Typhon>();
		npc.KindId = kind.Id;
		npc.Playable = playable;
		npc.Renderer = renderer;
		npc.DisplayName = kind.Title;
		npc.Faction = Factions.Monster;
		// A player should last a moment as even the smallest of them
		npc.MaxHealth = npc.Health = playable && !kind.Suicidal ? MathF.Max( kind.Health, 100 ) : kind.Health;
		npc.EyeHeight = height * 0.85f;
		root.Enabled = true;
		return root;
	}
}
