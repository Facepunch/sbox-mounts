namespace IdTech3.jedi;

public sealed partial class JediSaberWeapon
{
	private PlayerController animatedPlayer;
	private SkinnedModelRenderer playerRenderer;
	private readonly HashSet<ModelRenderer> hiddenCosmetics = new();
	private readonly JediCharacterPose playerPose = new();
	private GhoulBolt playerHand;
	private Action restorePlayer;
	private Transform playerHilt;
	private bool hasPlayerHilt;
	private float legsYaw;
	private float lastPoseClock;
	private bool hasLegsYaw;
	private void UpdatePlayerMode()
	{
		if ( !IsHeld || !IsActive || Holder is not PlayerController player )
		{
			RestorePlayerMode();
			return;
		}
		if ( animatedPlayer != player || playerRenderer != player.Renderer )
			RestorePlayerMode();
		if ( !player.Renderer.IsValid() )
			return;
		if ( animatedPlayer == null )
		{
			if ( Sandbox.Mounting.Directory.Get( "jediacademy" ) is not JediAcademyMount mount )
				return;
			var model = Model.Load( "mount://jediacademy/models/players/kyle/model.glm.vmdl" );
			if ( model.IsError )
				return;
			animatedPlayer = player;
			playerRenderer = player.Renderer;
			var renderer = playerRenderer;
			var oldModel = renderer.Model;
			var oldGraph = renderer.UseAnimGraph;
			var oldTransform = renderer.LocalTransform;
			var animator = player.UseAnimatorControls;
			var oldSequenceBlend = renderer.Sequence.Blending;
			var walkMode = player.Mode as Sandbox.Movement.MoveModeWalk;
			Action restoreWalk = null;
			if ( walkMode != null )
			{
				var acceleration = walkMode.GroundAcceleration;
				var friction = walkMode.Friction;
				var stop = walkMode.StopSpeed;
				var air = walkMode.AirAcceleration;
				var cap = walkMode.AirSpeedCap;
				var brake = player.BrakePower;
				restoreWalk = () => { if ( walkMode.IsValid() ) { walkMode.GroundAcceleration = acceleration; walkMode.Friction = friction; walkMode.StopSpeed = stop; walkMode.AirAcceleration = air; walkMode.AirSpeedCap = cap; } if ( player.IsValid() ) player.BrakePower = brake; };
				walkMode.GroundAcceleration = 10;
				walkMode.Friction = 6;
				walkMode.StopSpeed = 100;
				walkMode.AirAcceleration = 1;
				walkMode.AirSpeedCap = 250;
				player.BrakePower = 1;
			}
			var walk = player.WalkSpeed;
			var run = player.RunSpeed;
			var duck = player.DuckedSpeed;
			var jump = player.JumpSpeed;
			var runDefault = player.RunByDefault;
			var boost = player.EnableJumpBoost;
			var coyote = player.CoyoteTime;
			var holdJump = player.HoldToJump;
			var oldHoldBone = HoldBone;
			restorePlayer = () =>
			{
				restoreWalk?.Invoke();
				if ( renderer.IsValid() )
				{
					renderer.SceneModel?.ClearBoneOverrides();
					renderer.Model = oldModel;
					renderer.UseAnimGraph = oldGraph;
					renderer.Sequence.Blending = oldSequenceBlend;
					renderer.LocalTransform = oldTransform;
				}
				if ( player.IsValid() )
				{
					player.UseAnimatorControls = animator;
					player.WalkSpeed = walk;
					player.RunSpeed = run;
					player.DuckedSpeed = duck;
					player.JumpSpeed = jump;
					player.RunByDefault = runDefault;
					player.EnableJumpBoost = boost;
					player.CoyoteTime = coyote;
					player.HoldToJump = holdJump;
				}
				HoldBone = oldHoldBone;
			};
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			player.UseAnimatorControls = false;
			player.WalkSpeed = 125;
			player.RunSpeed = 250;
			player.DuckedSpeed = 125;
			player.JumpSpeed = 225;
			player.RunByDefault = true;
			player.EnableJumpBoost = false;
			player.CoyoteTime = 0;
			player.HoldToJump = false;
			HoldBone = "rhand";
			playerHand = GhoulBolt.Load( mount, "models/players/kyle/model.glm", model, "*r_hand" );
		}
		if ( !playerRenderer.IsValid() )
		{
			RestorePlayerMode();
			return;
		}
		HidePlayerCosmetics( player );
		var angles = player.EyeTransform.Rotation.Angles();
		playerRenderer.WorldPosition = player.WorldPosition;
		var viewRotation = Rotation.FromYaw( angles.yaw );
		var velocity = viewRotation.Inverse * (player.Velocity - player.GroundVelocity);
		var intent = viewRotation.Inverse * player.WishVelocity;
		var movement = JediPlayerLocomotion.Select( velocity, intent, player.IsOnGround, player.IsDucking, Ignited );
		float now = Time.Now;
		float dt = Math.Clamp( now - lastPoseClock, 0, .1f );
		lastPoseClock = now;
		if ( !hasLegsYaw )
		{
			legsYaw = movement.LegYaw;
			hasLegsYaw = true;
		}
		else
			legsYaw += (movement.LegYaw - legsYaw) * (1 - MathF.Exp( -dt * 15 ));
		playerRenderer.WorldRotation = viewRotation * Rotation.FromYaw( legsYaw );
		string legs = !player.IsOnGround && ForceJumping ? "both_forcejump1" : movement.Sequence;
		bool standing = player.IsOnGround && !player.IsDucking &&
			velocity.WithZ( 0 ).Length < 8 && intent.WithZ( 0 ).Length < 8;
		bool ignitionPose = standing && BladeTransitioning && !ShowingGuard && !SaberInFlight && ForcePushPose <= 0;
		bool spin = JediSaberRules.IsSpinningTransition( PoseSequence );
		bool fullBody = spin || ignitionPose || (SwingBusy && velocity.WithZ( 0 ).Length < 8 && player.IsOnGround && !player.IsDucking);
		if ( standing && Ignited && !fullBody )
			legs = "both_stand2idle1";
		if ( fullBody )
		{
			legs = PoseSequence;
			playerRenderer.Sequence.Name = legs;
			playerRenderer.Sequence.Time = PoseTime;
		}
		if ( playerPose.Apply( playerRenderer, legs, fullBody ? 1 : movement.Playback, FollowLocomotionTorso ? legs : PoseSequence, PoseTime, Math.Clamp( angles.pitch, -60, 60 ), -legsYaw, .1f, !fullBody && movement.MirrorLegs, followLegsTime: FollowLocomotionTorso, authoredFullBody: spin ) && playerHand != null )
		{
			playerHilt = playerRenderer.WorldTransform.ToWorld( playerHand.Evaluate( index => playerPose.BonePose( playerRenderer, index ) ) );
			hasPlayerHilt = true;
			if ( WorldModel.IsValid() )
				WorldModel.WorldTransform = SaberInFlight ? ThrownHilt : playerHilt;
		}
	}
	private void HidePlayerCosmetics( PlayerController player )
	{
		foreach ( var renderer in player.GameObject.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( renderer == playerRenderer || renderer.GameObject == WorldModel || !renderer.Enabled )
				continue;

			if ( !renderer.GameObject.Tags.Has( "clothing" ) &&
				(renderer is not SkinnedModelRenderer skinned || skinned.BoneMergeTarget != playerRenderer) )
				continue;

			hiddenCosmetics.Add( renderer );
			renderer.Enabled = false;
		}
	}

	private void RestorePlayerMode()
	{
		restorePlayer?.Invoke();
		foreach ( var renderer in hiddenCosmetics )
			if ( renderer.IsValid() )
				renderer.Enabled = true;
		hiddenCosmetics.Clear();
		restorePlayer = null;
		animatedPlayer = null;
		playerRenderer = null;
		playerHand = null;
		hasPlayerHilt = false;
		hasLegsYaw = false;
		playerPose.Dispose();
	}
}
