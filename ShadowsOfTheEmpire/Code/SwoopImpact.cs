using Sandbox;
using Sandbox.Npcs;
using System;

namespace ShadowsOfTheEmpire;

// Recover the existing actor, never clone a player or give the mount ownership
// of an NPC's death ragdoll. All state here belongs to one struck actor.
public sealed class SwoopImpact : Component, PlayerController.IEvents, ICameraModifier
{
	ModelPhysics physics;
	PlayerController controller;
	BaseNpc npc;
	SkinnedModelRenderer renderer;
	Rigidbody root;
	GameObject carrier;
	bool solid, mobile, gravity, frozeHull;
	bool input, animator, third, created, graph, npcBody, released;
	bool follow, ignoreRoot;
	Transform originalPose;
	float until;
	Vector3 hullSize, hullCenter;
	Guid session;

	internal static bool Strike( GameObject hit, GameObject rider, GameObject bike, Vector3 point, Vector3 velocity )
	{
		if ( !Networking.IsHost || !hit.IsValid() || !bike.IsValid() ||
			!float.IsFinite( velocity.LengthSquared ) || velocity.LengthSquared <= 0 ) return false;
		var player = hit.GetComponentInParent<PlayerController>();
		var actor = hit.GetComponentInParent<BaseNpc>();
		if ( actor is MountedNpc ) return false;
		var victim = player?.GameObject ?? actor?.GameObject;
		if ( !victim.IsValid() || victim == rider || victim.GetComponentInParent<BaseChair>().IsValid() ) return false;
		var receiver = victim.GetComponent<IDamageable>();
		if ( receiver == null || receiver.Health <= 0 || victim.GetComponent<SwoopImpact>( true ).IsValid() ) return false;
		float amount = 100 * Math.Clamp( velocity.Length / (70 * PcMeshes.SwoopScale), 0, 1 );
		var damage = new DamageInfo( amount, rider, bike ) { Origin = bike.WorldPosition, Position = point,
			Normal = -velocity.Normal, Impulse = velocity };
		damage.Tags.Add( "swoop" );
		float before = receiver.Health;
		receiver.OnDamage( damage );
		if ( !victim.IsValid() || victim.Tags.Has( "ragdoll" ) || receiver.Health <= 0 || receiver.Health >= before ) return true;
		if ( !player.IsValid() && !actor.IsValid() ) return true;

		var effect = Begin( player, actor, velocity, Guid.NewGuid() );
		if ( effect.IsValid() && player.IsValid() && victim.Network.Active )
			RemoteBegin( player.Id, effect.session, velocity );
		return true;
	}

	// The host deals damage and chooses recovery. Each peer drives its own
	// player mesh. A late message cannot release a newer knockdown.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void RemoteBegin( Guid id, Guid token, Vector3 velocity )
	{
		if ( Networking.IsHost || Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not PlayerController player ||
			!player.Active || player.GetComponent<IDamageable>() is not { Health: > 0 } ||
			player.GetComponentInParent<BaseChair>().IsValid() || player.GetComponent<SwoopImpact>( true ).IsValid() ) return;
		Begin( player, null, velocity, token );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void RemoteEnd( Guid id, Guid token, Vector3 position )
	{
		if ( Networking.IsHost || Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not PlayerController player ||
			!player.IsValid() || player.GetComponent<SwoopImpact>() is not {} effect || effect.session != token ) return;
		effect.Finish( player.IsProxy ? null : position );
	}

	static SwoopImpact Begin( PlayerController player, BaseNpc actor, Vector3 velocity, Guid token )
	{
		bool isNpc = actor.IsValid();
		if ( isNpc && (actor.PhysicsCarrier.IsValid() || actor.IsSeated) ) return null;
		var view = isNpc ? actor.Renderer : player.Renderer;
		if ( !view.IsValid() || !view.TryGetBoneTransform( "pelvis", out _ ) ) return null;
		var victim = isNpc ? actor.GameObject : player.GameObject;
		var body = view.GetComponent<ModelPhysics>( true );
		// BaseNpc owns its permanent knockdown/death component. Never create
		// a competing skeleton or take over an existing physics transition.
		if ( body.IsValid() ? body.Enabled || body.Renderer != view : isNpc ) return null;
		var effect = victim.AddComponent<SwoopImpact>( false );
		effect.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		effect.session = token;
		effect.controller = player;
		effect.npcBody = isNpc;
		effect.npc = actor;
		effect.renderer = view;
		effect.graph = view.UseAnimGraph;
		effect.created = !body.IsValid();
		if ( effect.created )
		{
			body = view.GameObject.AddComponent<ModelPhysics>( false );
			body.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
			body.Model = view.Model;
			body.Renderer = view;
		}
		effect.physics = body;
		// NPC renderers normally ignore the physics root. During a throw
		// that leaves the IK targets at the launch point. Let the pelvis
		// move only the visual child, never the controller's own hull.
		effect.follow = view.GameObject != victim && body.GameObject == view.GameObject;
		if ( effect.follow )
		{
			effect.originalPose = view.LocalTransform;
			effect.ignoreRoot = body.IgnoreRoot;
			body.IgnoreRoot = false;
		}
		effect.until = Time.Now + (Networking.IsHost ? 2 : 2.5f);
		if ( isNpc )
		{
			// Capture the walking hull before StartCarry suspends the mover.
			if ( victim.GetComponentInChildren<Collider>() is {} shape )
			{
				var box = shape.GetWorldBounds();
				effect.hullSize = box.Size;
				effect.hullCenter = box.Center - victim.WorldPosition;
			}
			// A lifetime token on the victim survives destruction of either bike.
			effect.carrier = view.GameObject;
			actor.StartCarry( effect.carrier );
		}
		else
		{
			effect.input = player.UseInputControls;
			effect.animator = player.UseAnimatorControls;
			effect.third = player.ThirdPerson;
			player.UseInputControls = player.UseAnimatorControls = false;
			if ( !player.IsProxy ) player.ThirdPerson = true;
		}
		effect.root = victim.GetComponent<Rigidbody>();
		if ( effect.root.IsValid() && effect.root.PhysicsBody is {} hull )
		{
			effect.frozeHull = true;
			effect.solid = hull.EnableSolidCollisions;
			effect.mobile = effect.root.MotionEnabled;
			effect.gravity = effect.root.Gravity;
			effect.root.Gravity = false;
			effect.root.Velocity = Vector3.Zero;
			effect.root.MotionEnabled = false;
			hull.EnableSolidCollisions = false;
		}
		effect.Enabled = true;
		body.Enabled = true;
		body.CopyBonesFrom( view, true );
		view.UseAnimGraph = false;
		foreach ( var part in body.Bodies )
			if ( part.Component.IsValid() ) part.Component.Velocity = velocity;
		if ( body.Bodies.Count == 0 ) { effect.Finish( null ); return null; }
		return effect;
	}

	// Sandbox composes the controller at order 0 and the player's
	// preferences at 50. Follow the actual body after bone merging.
	int ICameraModifier.CameraOrder => 100;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( camera != Scene.Camera || !controller.IsValid() || controller.IsProxy || !controller.Active ||
			!physics.IsValid() || !physics.Enabled || !physics.Renderer.IsValid() ||
			!physics.Renderer.TryGetBoneTransform( "pelvis", out var hips ) ) return;

		// The frozen controller remains at the impact point. Use only its
		// look direction, never the tumbling bone rotation or root offset.
		var focus = hips.Position + Vector3.Up * 8;
		var angles = controller.EyeAngles;
		var orbit = Rotation.From( Math.Clamp( angles.pitch + 12, -65, 75 ), angles.yaw, 0 );
		var trace = Scene.Trace.Sphere( 5, focus, focus - orbit.Forward * 160 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		view.Position = trace.StartedSolid ? focus : trace.EndPosition;
		view.Rotation = orbit;
	}

	void PlayerController.IEvents.PreInput()
	{
		if ( controller.IsValid() ) controller.UseInputControls = false;
	}

	bool Corpse => npcBody && (!npc.IsValid() || npc.Health <= 0 || GameObject.Tags.Has( "ragdoll" ));

	protected override void OnFixedUpdate()
	{
		if ( released ) { Destroy(); return; }
		if ( Corpse || !physics.IsValid() || !physics.Enabled || !renderer.IsValid() ||
			GetComponent<IDamageable>() is not { Health: > 0 } ||
			(npcBody && npc.PhysicsCarrier != carrier) ||
			(!npcBody && (!controller.IsValid() || controller.GetComponentInParent<BaseChair>().IsValid())) )
		{
			Finish( null );
			return;
		}
		if ( Time.Now < until ) return;
		Vector3? landing = null;
		if ( Networking.IsHost && renderer.TryGetBoneTransform( "pelvis", out var hips ) )
		{
			if ( !npcBody )
			{
				float width = controller.BodyRadius * 2;
				hullSize = new Vector3( width, width, controller.CurrentHeight ) * WorldScale;
				hullCenter = Vector3.Up * (hullSize.z * .5f);
			}
			if ( hullSize.z > 0 && hullSize.x > 0 && hullSize.y > 0 )
			{
				var down = Scene.Trace.Ray( hips.Position, hips.Position + Vector3.Down*hullSize.z )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( down.Hit && !down.StartedSolid && down.Normal.z > .7f )
				{
					var center = down.EndPosition + Vector3.Up*(hullSize.z*.5f + 1);
					var clear = Scene.Trace.Box( hullSize, center, center )
						.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
					if ( !clear.StartedSolid && !clear.Hit ) landing = center - hullCenter;
				}
			}
		}
		Finish( landing );
	}

	void Finish( Vector3? landing )
	{
		Release( landing );
		Destroy();
	}

	void Release( Vector3? landing )
	{
		if ( released ) return;
		released = true;
		// Native NPC death removes BaseNpc while keeping the same object,
		// renderer and physics bodies. From that point the corpse owns all three.
		if ( Corpse ) return;
		if ( physics.IsValid() && physics.Renderer == renderer )
		{
			physics.Enabled = false;
			if ( follow ) physics.IgnoreRoot = ignoreRoot;
			if ( created ) physics.Destroy();
		}
		if ( renderer.IsValid() )
		{
			renderer.ClearPhysicsBones();
			if ( follow )
			{
				renderer.LocalTransform = originalPose;
				renderer.Transform.ClearInterpolation();
			}
			renderer.UseAnimGraph = graph;
		}
		// Move only after releasing the world-space bone overrides.
		if ( landing.HasValue && GetComponent<IDamageable>() is { Health: > 0 } )
		{
			WorldPosition = landing.Value;
			Transform.ClearInterpolation();
		}
		if ( frozeHull && root.IsValid() && root.PhysicsBody is {} hull )
		{
			hull.EnableSolidCollisions = solid;
			root.MotionEnabled = mobile;
			root.Gravity = gravity;
		}
		if ( controller.IsValid() )
		{
			controller.UseInputControls = input;
			controller.UseAnimatorControls = animator;
			if ( !controller.IsProxy ) controller.ThirdPerson = third;
			if ( Networking.IsHost && GameObject.Network.Active ) RemoteEnd( controller.Id, session, WorldPosition );
		}
		if ( npc.IsValid() && npc.PhysicsCarrier == carrier ) npc.StopCarry( carrier );
	}

	protected override void OnDisabled() => Release( null );
	protected override void OnDestroy() => Release( null );
}
