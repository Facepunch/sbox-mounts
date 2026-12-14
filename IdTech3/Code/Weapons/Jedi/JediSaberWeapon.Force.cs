using Sandbox.Npcs;

namespace IdTech3.jedi;

public sealed partial class JediSaberWeapon
{
	private const float PushCost = 20;
	private const float JumpCost = 10;
	private const float ForceMaximum = 100;
	[Sync( SyncFlags.FromHost )] public float ForceEnergy { get; private set; } = ForceMaximum;

	// Test loadout. NPC skill maps to one of the three original power ranks.
	[Property, Range( 1, 3 )] public int ForceRank { get; set; } = 2;
	private int ForceLevel => Holder is JediNpc npc ? Math.Clamp( (npc.Skill + 1) / 2, 1, 3 ) : Math.Clamp( ForceRank, 1, 3 );
	private TimeUntil nextForcePush;
	[Sync( SyncFlags.FromHost )] private TimeUntil ForcePushPose { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil ForceJumpPose { get; set; }
	public bool ForceJumping => ForceJumpPose > 0;
	private TimeUntil forceRegenDelay;
	private TimeUntil nextJumpRequest;
	private TimeUntil jumpGroundGrace;
	private bool usedForceJump;
	private TimeSince jumpHeld;
	private bool wasJumpHeld;
	private bool jumpReleasedInAir;

	private static float JumpStrength( int level ) => level switch { 1 => 420, 2 => 590, _ => 840 };

	private void UpdateForceInput()
	{
		if ( !IsHeld || !IsActive || Owner is not { IsValid: true } player )
			return;

		bool jumping = Input.Down( "jump" );
		if ( jumping && !wasJumpHeld )
			jumpHeld = 0;
		if ( player.IsOnGround )
			jumpReleasedInAir = false;
		else if ( !jumping )
			jumpReleasedInAir = true;
		wasJumpHeld = jumping;

		if ( !Input.Suppressed && !Mouse.Visible && Input.Keyboard.Pressed( "H" ) )
			RequestForcePush();

		if ( jumping && !jumpReleasedInAir && jumpHeld >= .12f && !player.IsOnGround &&
			player.Velocity.z > 0 && ForceEnergy >= JumpCost && nextJumpRequest <= 0 )
		{
			nextJumpRequest = .15f;
			RequestForceJump();
		}
	}

	private void UpdateForceHost()
	{
		if ( forceRegenDelay <= 0 && ForceEnergy < ForceMaximum )
			ForceEnergy = Math.Min( ForceMaximum, ForceEnergy + 10 * Time.Delta );

		if ( usedForceJump && jumpGroundGrace <= 0 &&
			(Holder is PlayerController { IsOnGround: true } || Holder is JediNpc { IsOnGround: true }) )
			usedForceJump = false;
	}

	private bool CanSpendForce( float cost ) => Networking.IsHost && IsHeld && IsActive &&
		!SwingBusy && !BladeTransitioning && ForceEnergy >= cost;

	private void SpendForce( float cost )
	{
		ForceEnergy -= cost;
		forceRegenDelay = 1;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void RequestForceJump()
	{
		if ( !CanSpendForce( JumpCost ) || usedForceJump || Owner is not { IsValid: true } player ||
			player.IsOnGround || player.Velocity.z <= 0 || !player.Body.IsValid() )
			return;

		usedForceJump = true;
		jumpGroundGrace = .25f;
		ForceJumpPose = .8f;
		SpendForce( JumpCost );
		BoostForceJump( JumpStrength( ForceLevel ) );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void BoostForceJump( float speed )
	{
		if ( Owner is not { IsValid: true } player || player.IsOnGround || !player.Body.IsValid() )
			return;

		player.PreventGrounding( .2f );
		player.Body.Velocity = player.Body.Velocity.WithZ( Math.Max( speed, player.Body.Velocity.z ) );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void RequestForcePush()
	{
		if ( Owner is { IsValid: true } player )
			ForcePush( player.EyeTransform, Rpc.Caller?.IsHost == true );
	}

	private bool ForcePush( Transform eye, bool allowProps, GameObject preferredTarget = null )
	{
		if ( !CanSpendForce( PushCost ) || nextForcePush > 0 )
			return false;

		int level = ForceLevel;
		float range = level == 1 ? 512 : 1024;
		float minDot = level == 2 ? .866f : .6f;
		var targets = new List<( Rigidbody Body, Vector3 Direction, float Distance )>();

		bool CanPush( Rigidbody body )
		{
			if ( !body.IsValid() || body.IsProxy || !body.PhysicsBody.IsValid() || body.GameObject == Attacker ||
				body.GameObject.GetComponentInParent<PlayerController>().IsValid() )
				return false;

			if ( body.GetComponent<BaseNpc>() is { } npc )
				return npc.Health > 0 && !npc.PhysicsCarrier.IsValid() &&
					(Holder is not JediNpc || body.GameObject == preferredTarget);

			return allowProps && body.MotionEnabled && !body.GameObject.GetComponentInParent<BaseInventoryItem>().IsValid();
		}

		SceneTraceResult Trace( Vector3 end ) => Scene.Trace.Ray( eye.Position, end )
			.IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "viewmodel" ).Run();

		if ( level == 1 )
		{
			var hit = Trace( eye.Position + eye.Forward * range );
			var body = hit.GameObject?.GetComponentInParent<Rigidbody>();
			if ( CanPush( body ) )
				targets.Add( (body, eye.Forward, eye.Position.Distance( hit.EndPosition )) );
		}
		else
		{
			var candidates = Scene.GetAllComponents<Rigidbody>()
				.Where( CanPush )
				.Select( body => (Body: body, Offset: (body.GetComponent<BaseNpc>()?.EyePosition ?? body.WorldPosition) - eye.Position) )
				.Where( x => x.Offset.LengthSquared <= range * range && x.Offset.Normal.Dot( eye.Forward ) >= minDot )
				.OrderBy( x => x.Offset.LengthSquared );
			foreach ( var (body, offset) in candidates.Take( 32 ) )
			{
				var hit = Trace( eye.Position + offset );
				if ( (hit.Hit || hit.StartedSolid) && hit.GameObject?.GetComponentInParent<Rigidbody>() != body )
					continue;
				targets.Add( (body, offset.Normal, offset.Length) );
				if ( targets.Count == 12 )
					break;
			}
		}

		if ( preferredTarget.IsValid() && targets.Count == 0 )
			return false;

		nextForcePush = .65f;
		ForcePushPose = .6f;
		SpendForce( PushCost );
		SaberSound( "sound/weapons/force/push.wav", eye.Position );
		foreach ( var (body, direction, distance) in targets )
		{
			float strength = Math.Max( 16, 256 * level - distance * .7f );
			var velocity = direction.WithZ( 0 ).Normal * strength + Vector3.Up * 45;
			if ( body.GetComponent<BaseNpc>() is { } npc )
				npc.Launch( velocity );
			else
				body.ApplyImpulse( velocity * Math.Min( body.PhysicsBody.Mass, 250f ) );
		}
		return true;
	}

	internal bool TryNpcForce( JediNpc npc, GameObject target, Vector3 aimPoint )
	{
		if ( !target.IsValid() || !npc.SearchAndDestroy || !npc.IsOnGround )
			return false;

		var offset = target.WorldPosition - npc.WorldPosition;
		float horizontal = offset.WithZ( 0 ).Length;
		var facing = npc.WorldRotation.Forward;
		if ( target.GetComponent<JediNpc>()?.Weapon is JediSaberWeapon { Attacking: true } &&
			horizontal < 128 && facing.Dot( offset.WithZ( 0 ).Normal ) > .6f )
		{
			var aim = Rotation.LookAt( aimPoint - npc.EyePosition );
			if ( ForcePush( new Transform( npc.EyePosition, aim ), false, target ) )
				return true;
		}

		if ( !CanSpendForce( JumpCost ) || usedForceJump || offset.z < 42 ||
			offset.z > (ForceLevel == 1 ? 96 : ForceLevel == 2 ? 192 : 384) || horizontal is < 24 or > 280 ||
			facing.Dot( offset.WithZ( 0 ).Normal ) < .6f )
			return false;

		var lift = Scene.Trace.Box( JediNpc.Hull, npc.WorldPosition + Vector3.Up, npc.WorldPosition + Vector3.Up * 72 )
			.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run();
		if ( lift.Hit || lift.StartedSolid )
			return false;

		usedForceJump = true;
		jumpGroundGrace = .25f;
		ForceJumpPose = .8f;
		SpendForce( JumpCost );
		float jumpSpeed = offset.z < 96 ? JumpStrength( 1 ) : offset.z < 192 ? JumpStrength( 2 ) : JumpStrength( 3 );
		npc.Launch( offset.WithZ( 0 ).Normal * 250 + Vector3.Up * jumpSpeed );
		return true;
	}
}
