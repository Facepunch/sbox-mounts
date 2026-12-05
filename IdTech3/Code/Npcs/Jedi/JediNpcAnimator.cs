namespace IdTech3.jedi;

/// <summary>Original NPC sequences using the shared player/NPC pose composer.</summary>
[Hide]
public sealed class JediNpcAnimator : Component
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
		var velocity = Npc.Animation?.MoveVelocity ?? Npc.BotVelocity;
		if ( Npc.BotVelocity.WithZ( 0 ).Length > velocity.WithZ( 0 ).Length )
			velocity = Npc.BotVelocity;
		var local = Npc.WorldRotation.Inverse * velocity;
		var locomotion = JediPlayerLocomotion.Select( local, local, !Npc.IsAirborne, false, Npc.Weapon is JediSaberWeapon { Ignited: true } );
		string legs = Npc.IsAirborne && Npc.Weapon is JediSaberWeapon { ForceJumping: true } ? "both_forcejump1" : locomotion.Sequence;
		bool pistol = Npc.Weapon is JediWeapon gun && gun.WeaponId is JediWeaponId.BlasterPistol or JediWeaponId.Bryar;
		string torso = shotAge < .25f ? (pistol ? "both_attack2" : "both_attack3") : (pistol ? "torso_weaponready2" : "torso_weaponready3");
		float time = shotAge < .25f ? shotAge : 0;
		bool followLegsTime = false;
		if ( Npc.Weapon is JediSaberWeapon saber )
		{
			followLegsTime = saber.FollowLocomotionTorso;
			torso = followLegsTime ? legs : saber.PoseSequence;
			time = saber.PoseTime;
		}
		const float blend = .09f;
		if ( !pose.Apply( renderer, legs, locomotion.Playback, torso, time, Npc.AimPitch, blendSeconds: blend, mirrorLegs: locomotion.MirrorLegs, followLegsTime: followLegsTime )
			&& (Npc.Weapon is not JediSaberWeapon || !pose.Apply( renderer, legs, locomotion.Playback, "both_stand2", 0, Npc.AimPitch, blendSeconds: blend, mirrorLegs: locomotion.MirrorLegs )) )
			return;
		UpdateHeldWeapon( renderer, model, usePhysicsPose: false );
	}

	private void UpdateHeldWeapon( SkinnedModelRenderer renderer, Model model, bool usePhysicsPose )
	{
		if ( renderer.SceneModel == null )
			return;
		string mountId = Npc.ModelPath?.StartsWith( "mount://jk2/", StringComparison.Ordinal ) == true ? "jk2" : "jediacademy";
		mountTask ??= GetMount( mountId );
		if ( mountTask.IsCompletedSuccessfully && boltModel != model )
		{
			weaponBolt = GhoulBolt.Load( mountTask.Result, Npc.ModelPath[$"mount://{mountId}/".Length..^5], model, "*r_hand" );
			boltModel = model;
		}
		if ( Npc.Weapon is JediWeapon weapon && weapon.WorldModel.IsValid() && weaponBolt != null )
		{
			weapon.WorldModel.SetParent( Npc.GameObject, true );
			var hand = renderer.WorldTransform.ToWorld( weaponBolt.Evaluate( index => usePhysicsPose
				? renderer.WorldTransform.ToLocal( renderer.SceneModel.GetBoneWorldTransform( index ) )
				: pose.BonePose( renderer, index ) ) );
			if ( weapon is JediSaberWeapon heldSaber )
				heldSaber.SetNpcSaberHand( hand );
			else
				weapon.WorldModel.WorldTransform = hand;
		}
	}
	private static async Task<JediMount> GetMount( string ident ) => await Sandbox.Mounting.Directory.Mount( ident ) as JediMount;
	protected override void OnDisabled()
	{
		ragdollOwnsPose = false;
		Npc?.Renderer?.SceneModel?.ClearBoneOverrides();
		pose.Dispose();
	}
}
