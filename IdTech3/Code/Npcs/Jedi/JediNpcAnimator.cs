namespace IdTech3.jedi;

/// <summary>Original NPC sequences using the shared player/NPC pose composer.</summary>
[Hide]
public sealed partial class JediNpcAnimator : Component
{
	[Property]
	public JediNpc Npc
	{
		get; set;
	}
	private readonly JediCharacterPose pose = new();
	private Task<JediMount> mountTask;
	private GhoulBolt weaponBolt;
	private Model boltModel;
	private bool ragdollOwnsPose;
	private int lastShot;
	private TimeSince shotAge = 10;
	protected override void OnUpdate()
	{
		var renderer = Npc?.Renderer;
		if ( !renderer.IsValid() || renderer.Model is not { IsError: false } model )
			return;
		UpdateDroidAudio( renderer );
		if ( Npc.Profile?.Model == "mouse" )
			return;
		// Native knockdown binds temporary ModelPhysics to this renderer.
		// Leave physics bones alone while it is down and discard the pre-knockdown blend.
		if ( Npc.IsKnockedDown )
		{
			if ( !ragdollOwnsPose )
			{
				ragdollOwnsPose = true;
				renderer.SceneModel?.ClearBoneOverrides();
				pose.Dispose();
			}
			UpdateHeldWeapon( renderer, model, usePhysicsPose: true );
			return;
		}
		if ( ragdollOwnsPose )
		{
			ragdollOwnsPose = false;
			lastShot = Npc.ShotsFired;
			shotAge = 10;
		}
		if ( Npc.ShotsFired != lastShot )
		{
			lastShot = Npc.ShotsFired;
			shotAge = 0;
		}
		if ( Npc.CreatureAttackDuration > 0 )
		{
			UpdateCreaturePose( renderer );
			return;
		}
		if ( Npc.Movement is Sandbox.Npcs.Layers.FlyingLayer )
		{
			var sequences = renderer.Sequence.SequenceNames;
			string flightPose = sequences.Contains( "glider_fly" ) ? "glider_fly"
				: shotAge < .35f && sequences.Contains( "both_attack1" ) ? "both_attack1"
				: Npc.Engaged && sequences.Contains( "both_run1" ) ? "both_run1"
				: sequences.Contains( "both_stand1" ) ? "both_stand1" : "bind_pose";
			if ( renderer.Sequence.Name != flightPose )
			{
				renderer.Sequence.Name = flightPose;
				renderer.Sequence.Time = 0;
			}
			renderer.Sequence.Looping = flightPose != "both_attack1";
			return;
		}
		var velocity = Npc.Animation?.MoveVelocity ?? Npc.BotVelocity;
		if ( Npc.BotVelocity.WithZ( 0 ).Length > velocity.WithZ( 0 ).Length )
			velocity = Npc.BotVelocity;
		if ( Npc.Profile?.Model == "mark1" )
		{
			UpdateMarkOnePose( renderer, velocity.WithZ( 0 ).Length );
			return;
		}
		var local = Npc.WorldRotation.Inverse * velocity;
		var locomotion = JediPlayerLocomotion.Select( local, local, !Npc.IsAirborne, false, Npc.Weapon is JediSaberWeapon { Ignited: true } );
		bool hasCustomGait = Npc.HasBipedDroidRig || Npc.UsesHeavyTrooperGait;
		if ( hasCustomGait && !Npc.IsAirborne )
			locomotion = SelectGroundGait( local, renderer.Sequence.SequenceNames.Contains( "both_walkback1" ) );
		string legs = Npc.IsAirborne && Npc.Weapon is JediSaberWeapon { ForceJumping: true } ? "both_forcejump1" : locomotion.Sequence;
		bool pistol = Npc.Weapon is JediWeapon gun && gun.WeaponId is JediWeaponId.BlasterPistol or JediWeaponId.Bryar;
		string torso = shotAge < .25f ? (pistol ? "both_attack2" : "both_attack3") : (pistol ? "torso_weaponready2" : "torso_weaponready3");
		float time = shotAge < .25f ? shotAge : 0;
		bool thermal = Npc.Weapon is JediWeapon { WeaponId: JediWeaponId.Thermal };
		if ( thermal )
		{
			// BOTH_THERMAL_THROW is 16 frames at 10 fps in the shipped humanoid GLA.
			if ( shotAge < JediNpc.ThermalThrowDuration )
			{
				torso = "both_thermal_throw";
				time = shotAge;
			}
			else
			{
				torso = Npc.Charging ? "both_thermal_ready" : "torso_weaponready10";
				time = Npc.Charging ? .3f : 0;
			}
		}
		bool followLegsTime = false;
		if ( Npc.Weapon is JediSaberWeapon saber )
		{
			followLegsTime = saber.FollowLocomotionTorso;
			torso = followLegsTime ? legs : saber.PoseSequence;
			time = saber.PoseTime;
		}
		if ( !Npc.Weapon.IsValid() && Npc.InnateAttack == JediNpcAttack.None )
		{
			torso = legs;
			followLegsTime = true;
		}
		if ( hasCustomGait && !renderer.Sequence.SequenceNames.Contains( torso ) )
		{
			torso = legs;
			followLegsTime = true;
		}
		bool spin = JediSaberRules.IsSpinningTransition( torso ) && renderer.Sequence.SequenceNames.Contains( torso );
		if ( spin )
			legs = torso;
		const float blend = .09f;
		if ( !pose.Apply( renderer, legs, spin ? 1 : locomotion.Playback, torso, time, Npc.AimPitch, blendSeconds: blend, mirrorLegs: !spin && locomotion.MirrorLegs, followLegsTime: followLegsTime, authoredFullBody: spin )
			&& (Npc.Weapon is not JediSaberWeapon || !pose.Apply( renderer, legs, locomotion.Playback, "both_stand2", 0, Npc.AimPitch, blendSeconds: blend, mirrorLegs: locomotion.MirrorLegs )) )
		{
			// Non-humanoid GLA rigs provide their own full-body sequences.
			var names = renderer.Sequence.SequenceNames;
			var sequence = !thermal && shotAge < .4f
				? names.FirstOrDefault( name => name.StartsWith( "both_attack", StringComparison.Ordinal ) )
				: null;
			sequence ??= names.Contains( legs ) ? legs : velocity.WithZ( 0 ).Length > 8
				? names.FirstOrDefault( name => name.StartsWith( "both_run", StringComparison.Ordinal ) || name.StartsWith( "both_walk", StringComparison.Ordinal ) )
				: null;
			sequence ??= names.FirstOrDefault( name => name.StartsWith( "both_stand", StringComparison.Ordinal ) ) ?? "bind_pose";
			if ( renderer.Sequence.Name != sequence )
				renderer.Sequence.Name = sequence;
			UpdateHeldWeapon( renderer, model, usePhysicsPose: true );
			return;
		}
		UpdateHeldWeapon( renderer, model, usePhysicsPose: false );
	}

	private void UpdateMarkOnePose( SkinnedModelRenderer renderer, float speed )
	{
		var (walk, run) = Npc.GroundGaitSpeeds;
		bool moving = speed >= 8;
		bool running = speed > (walk + run) * .5f;
		bool attacking = !moving && shotAge < .7f;
		string sequence = moving ? (running ? "both_run1" : "both_walk1")
			: attacking ? "both_attack2" : "both_stand1";
		if ( renderer.Sequence.Name != sequence )
		{
			renderer.SceneModel?.ClearBoneOverrides();
			renderer.Sequence.Name = sequence;
			renderer.Sequence.Time = 0;
		}
		renderer.Sequence.Looping = !attacking;
		renderer.Sequence.PlaybackRate = moving ? Math.Clamp( speed / (running ? run : walk), .25f, 2 ) : 1;
		if ( attacking )
			renderer.Sequence.Time = shotAge;
	}

	private JediPlayerLocomotion.Pose SelectGroundGait( Vector3 velocity, bool hasBackwardClip )
	{
		float speed = velocity.WithZ( 0 ).Length;
		if ( speed < 8 )
			return new( "both_stand1", 0, 1 );
		var (walk, run) = Npc.GroundGaitSpeeds;
		bool running = !Npc.UsesHeavyTrooperGait && speed > (walk + run) * .5f;
		bool backwards = hasBackwardClip && velocity.x < -8;
		string sequence = backwards ? "both_walkback1" : running ? "both_run1" : "both_walk1";
		float referenceSpeed = running && !backwards ? run : walk;
		return new( sequence, 0, Math.Clamp( speed / referenceSpeed, .25f, 2 ) );
	}

	private void UpdateCreaturePose( SkinnedModelRenderer renderer )
	{
		string attack = Npc.CreatureAttackSequence;
		var names = renderer.Sequence.SequenceNames;
		bool attacking = shotAge < Npc.CreatureAttackDuration && names.Contains( attack );
		float speed = Npc.BotVelocity.WithZ( 0 ).Length;
		string sequence = attacking ? attack
			: speed > 160 && names.Contains( "both_run1" ) ? "both_run1"
			: speed > 8 && names.Contains( "both_walk1" ) ? "both_walk1"
			: "both_stand1";
		if ( !names.Contains( sequence ) )
			sequence = names.Contains( "idle" ) ? "idle" : "bind_pose";

		renderer.SceneModel?.ClearBoneOverrides();
		if ( renderer.Sequence.Name != sequence )
		{
			renderer.Sequence.Name = sequence;
			renderer.Sequence.Time = 0;
		}
		renderer.Sequence.Looping = !attacking;
		renderer.Sequence.PlaybackRate = 1;
		if ( attacking )
			renderer.Sequence.Time = shotAge;
	}

	private void UpdateHeldWeapon( SkinnedModelRenderer renderer, Model model, bool usePhysicsPose )
	{
		if ( renderer.SceneModel == null || (!Npc.Weapon.IsValid() && !Npc.CarriedAttackModel.IsValid()) )
			return;
		string mountId = Npc.ModelPath?.StartsWith( "mount://jk2/", StringComparison.Ordinal ) == true ? "jk2" : "jediacademy";
		mountTask ??= GetMount( mountId );
		if ( mountTask.IsCompletedSuccessfully && boltModel != model )
		{
			weaponBolt = GhoulBolt.Load( mountTask.Result, Npc.ModelPath[$"mount://{mountId}/".Length..^5], model, "*r_hand" );
			boltModel = model;
		}
		if ( weaponBolt == null )
			return;
		var weapon = Npc.Weapon as JediWeapon;
		var heldModel = weapon?.WorldModel ?? Npc.CarriedAttackModel;
		if ( !heldModel.IsValid() )
			return;
		heldModel.SetParent( Npc.GameObject, true );
		var hand = renderer.WorldTransform.ToWorld( weaponBolt.Evaluate( index => usePhysicsPose
			? renderer.WorldTransform.ToLocal( renderer.SceneModel.GetBoneWorldTransform( index ) )
			: pose.BonePose( renderer, index ) ) );
		if ( weapon is JediSaberWeapon heldSaber )
			heldSaber.SetNpcSaberHand( hand );
		else
			heldModel.WorldTransform = hand;
	}
	private static async Task<JediMount> GetMount( string ident ) => await Sandbox.Mounting.Directory.Mount( ident ) as JediMount;
	protected override void OnDisabled()
	{
		StopDroidAudio();
		ragdollOwnsPose = false;
		Npc?.Renderer?.SceneModel?.ClearBoneOverrides();
		pose.Dispose();
	}
}
