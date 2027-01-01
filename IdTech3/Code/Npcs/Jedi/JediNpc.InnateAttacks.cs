using Sandbox.Npcs;

namespace IdTech3.jedi;

public enum JediNpcAttack
{
	None, Melee, Bolt
}

public sealed partial class JediNpc
{
	private static readonly JediSaberColor[] RandomJediColors =
		[JediSaberColor.Blue, JediSaberColor.Green, JediSaberColor.Yellow, JediSaberColor.Orange, JediSaberColor.Purple];

	private float nextInnateAttack, creatureImpactAt;
	private GameObject creatureAttackTarget;
	private BaseNpc rancorHeldNpc;
	[Sync( SyncFlags.FromHost )] private int RancorGrabVariant { get; set; }

	// Durations from the creatures' shipped animation.cfg files.
	private bool IsRancor => Profile?.Model is "rancor" or "mutant_rancor";
	internal string CreatureAttackSequence => IsRancor ? RancorGrabVariant switch
	{
		1 => "both_attack2",
		2 => "both_attack10",
		3 => "both_attack11",
		_ => "both_melee1"
	} : "both_attack1";
	internal float CreatureAttackDuration => Profile?.Model switch
	{
		"rancor" or "mutant_rancor" => RancorGrabVariant == 0 ? 1.5f : 2.15f,
		"wampa" => 1.55f,
		"howler" => 1.8f,
		_ => 0
	};

	private bool UpdateCreatureAttack()
	{
		if ( CreatureAttackDuration <= 0 || clock >= nextInnateAttack )
		{
			creatureAttackTarget = null;
			ReleaseRancorVictim();
			return false;
		}

		Movement?.Stop();
		Animation?.SetMove( Vector3.Zero );
		UpdateRancorVictim();
		if ( clock < creatureImpactAt || !creatureAttackTarget.IsValid() )
			return true;

		var target = creatureAttackTarget;
		creatureAttackTarget = null;
		if ( !ValidEnemy( target ) || IsSquadmate( target ) )
			return true;

		var point = JediAimPoint( target );
		var offset = point - EyePosition;
		if ( offset.Length > 100 || WorldRotation.Forward.Dot( offset.WithZ( 0 ).Normal ) < .85f ||
			TraceInnateAttack( point, 8 ) is not Component victim || victim.GameObject != target )
			return true;

		if ( IsRancor && RancorGrabVariant != 0 && target.GetComponent<BaseNpc>() is { } npc &&
			!npc.PhysicsCarrier.IsValid() && GetRancorHand() is { } hand )
		{
			npc.StartCarry( GameObject );
			if ( npc.PhysicsCarrier == GameObject )
			{
				rancorHeldNpc = npc;
				npc.WorldPosition = hand;
			}
		}
		else if ( RancorGrabVariant == 0 )
		{
			((IDamageable)victim).OnDamage( new DamageInfo( 30, GameObject, GameObject ) );
		}
		return true;
	}

	private Vector3? GetRancorHand()
	{
		if ( Renderer?.SceneModel is { } sceneModel && Renderer.Model?.Bones.GetBone( "R_hand_bone" ) is { } hand )
			return sceneModel.GetBoneWorldTransform( hand.Index ).Position;
		return null;
	}

	private void UpdateRancorVictim()
	{
		if ( !rancorHeldNpc.IsValid() )
			return;
		if ( rancorHeldNpc.PhysicsCarrier != GameObject || rancorHeldNpc.Health <= 0 || GetRancorHand() is not { } hand )
		{
			ReleaseRancorVictim();
			return;
		}

		rancorHeldNpc.WorldPosition = hand;
		if ( rancorHeldNpc.GetComponent<Rigidbody>() is { } body )
		{
			body.Velocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
		}
	}

	private void ReleaseRancorVictim()
	{
		if ( rancorHeldNpc.IsValid() && rancorHeldNpc.PhysicsCarrier == GameObject )
			rancorHeldNpc.StopCarry( GameObject );
		rancorHeldNpc = null;
	}

	private IDamageable TraceInnateAttack( Vector3 point, float radius )
	{
		var hit = Scene.Trace.Ray( EyePosition, point ).Radius( radius ).UseHitboxes()
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "jedi_projectile", "viewmodel" ).Run();
		return hit.GameObject?.GetComponentInParent<IDamageable>();
	}

	private static JediSaberColor RandomJediSaberColor() => RandomJediColors[Game.Random.Int( 0, RandomJediColors.Length - 1 )];

	private void TryInnateAttack( Vector3 point, bool visible, float dt )
	{
		var aim = Rotation.LookAt( point - EyePosition ).Angles();
		yaw = JediBotCombat.TurnAxis( yaw, aim.yaw, ref yawSpeed, Profile.CombatTurnSpeed, Profile.MaxTurn, dt );
		WorldRotation = Rotation.FromYaw( yaw );
		if ( !visible || clock < nextInnateAttack || clock - acquired < Profile.ReactionMilliseconds( Skill ) / 1000f )
			return;

		bool melee = InnateAttack == JediNpcAttack.Melee;
		float range = melee ? 100 : 1024;
		var offset = point - EyePosition;
		if ( offset.Length > range || WorldRotation.Forward.Dot( offset.WithZ( 0 ).Normal ) < .85f )
			return;

		var victim = TraceInnateAttack( point, melee ? 8 : 3 );
		if ( victim is not Component target || target.GameObject != enemy || ShouldAvoidShooting( target.GameObject ) )
			return;

		if ( melee && CreatureAttackDuration > 0 )
		{
			RancorGrabVariant = 0;
			if ( IsRancor && target is BaseNpc npc && !npc.PhysicsCarrier.IsValid() && Game.Random.Int( 0, 1 ) == 0 )
			{
				float height = target.WorldPosition.z - WorldPosition.z;
				RancorGrabVariant = height >= 128 ? 3 : height >= 64 ? 2 : 1;
			}
			nextInnateAttack = clock + CreatureAttackDuration;
			creatureImpactAt = clock + (IsRancor ? (RancorGrabVariant == 0 ? .9f : .8f) : CreatureAttackDuration * .45f);
			creatureAttackTarget = target.GameObject;
			ShotsFired++;
			Movement?.Stop();
			return;
		}

		nextInnateAttack = clock + (melee ? 1f : .8f);
		ShotsFired++;
		if ( melee )
		{
			victim.OnDamage( new DamageInfo( 30, GameObject, GameObject ) );
			return;
		}

		using var scope = Scene.Push();
		var projectileObject = new GameObject( false, "NPC energy bolt" );
		projectileObject.NetworkMode = NetworkMode.Object;
		projectileObject.WorldPosition = EyePosition;
		projectileObject.WorldRotation = Rotation.LookAt( offset );
		projectileObject.Tags.Add( "jedi_projectile" );
		var projectile = projectileObject.AddComponent<JediProjectile>();
		projectile.WeaponId = JediWeaponId.Blaster;
		projectile.Shot = JediShotPlan.Build( JediWeaponId.Blaster, false )[0];
		projectile.Attacker = GameObject;
		projectile.Weapon = GameObject;
		projectile.LaunchPosition = EyePosition;
		projectile.Velocity = offset.Normal * projectile.Shot.Speed;
		projectileObject.Enabled = true;
		projectileObject.NetworkSpawn( true, null );
	}
}