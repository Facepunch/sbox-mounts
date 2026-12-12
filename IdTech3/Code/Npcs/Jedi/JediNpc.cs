using Sandbox.Npcs;
using Sandbox.Npcs.Layers;


namespace IdTech3.jedi;

/// <summary>Native NPC lifecycle with a host-side Jedi Academy MP aiming and combat brain.</summary>
[Title( "Jedi Academy MP Bot" ), Category( "Jedi Academy" )]
public sealed partial class JediNpc : BaseCombatNpc
{
	[Property, Sync, Title( "Search and Destroy" )] public bool SearchAndDestroy { get; set; } = true;
	[Property] public bool AttacksOtherSpecies { get; set; }
	[Property] public bool RandomSaber { get; set; }
	[Property] public JediNpcAttack InnateAttack { get; set; }
	[Property] public GameObject CarriedAttackModel { get; set; }
	[Property, Sync] public JediSaberColor SaberColor { get; set; } = JediSaberColor.Blue;
	[Property]
	public string FixedWeaponPath
	{
		get; set;
	}
	[Property, Sync]
	public string ProfileId
	{
		get; set;
	}
	[Property, Sync]
	public string ModelPath
	{
		get; set;
	}
	[Property, Sync] public int Skill { get; set; } = 3;
	[Property, Sync]
	public JediNpcDisposition Allegiance
	{
		get; set;
	}
	[Property, Sync] public int Armor { get; set; } = 25;
	[Property, Sync]
	public float AimPitch
	{
		get; set;
	}
	[Property, Sync]
	public int ShotsFired
	{
		get; set;
	}
	[Sync]
	public bool Engaged
	{
		get; private set;
	}
	public bool ForceEnabled => Weapon is JediSaberWeapon && Profile?.Model != "saber_droid";
	public GameObject Enemy => enemy;
	public JediBotProfile Profile
	{
		get; private set;
	}
	private GameObject enemy, aggressor;
	private float clock, acquired, lastSeen, nextScan, nextOffset;
	private float yaw, pitch, yawSpeed, pitchSpeed, yawOffset, pitchOffset;
	private float chargeUntil;
	private Vector3 lastPosition, lastKnownPoint;
	private float overhealSeconds;
	private float droidFleeUntil;
	private Vector3 droidFleeFrom;
	public Vector3 BotVelocity
	{
		get; private set;
	}
	// Movement values from the shipped single-player NPC definitions.
	private (float Walk, float Run, bool Droid) SinglePlayerMovement => Profile?.Model switch
	{
		"gonk" => (30, 40, true),
		"mouse" => (150, 500, true),
		"protocol" or "r2d2" or "r5d2" or "interrogator" or "probe" => (50, 150, true),
		"assassin_droid" => (55, 200, true),
		"saber_droid" => (60, 200, true),
		"sentry" => (250, 400, true),
		"hazardtrooper" => (55, 65, false),
		"rockettrooper" => (55, 150, false),
		"galak_mech" => (45, 150, true),
		"glider" => (50, 150, false),
		"mark1" => (70, 150, true),
		"mark2" => (75, 150, true),
		"minemonster" => (50, 210, false),
		_ => default
	};
	private bool IsDroid => SinglePlayerMovement.Droid;
	internal bool HasBipedDroidRig => Profile?.Model is "saber_droid" or "assassin_droid" or "protocol" or "gonk";
	internal bool UsesHeavyTrooperGait => Profile?.Model == "hazardtrooper";
	internal (float Walk, float Run) GroundGaitSpeeds => (SinglePlayerMovement.Walk, SinglePlayerMovement.Run);
	private bool HasSinglePlayerMovement => SinglePlayerMovement.Walk > 0;
	private float PatrolSpeed => HasSinglePlayerMovement ? SinglePlayerMovement.Walk : 250;
	private float CombatSpeed => HasSinglePlayerMovement ? SinglePlayerMovement.Run : 250;
	private bool IsPassiveDroid => IsDroid && Allegiance == JediNpcDisposition.Neutral && InnateAttack == JediNpcAttack.None && !Weapon.IsValid();

	[Property] internal float BodyScale { get; set; } = 1;
	internal static readonly BBox MouseHull = new( new Vector3( -8, -8, 0 ), new Vector3( 8, 8, 16 ) );
	private BBox MovementHull => Profile?.Model == "mouse" ? MouseHull : new( Hull.Mins * BodyScale, Hull.Maxs * BodyScale );

	public const float VisualGroundClearance = 0.1f;
	public static readonly BBox Hull = new( new Vector3( -15, -15, 0 ), new Vector3( 15, 15, 64 ) );

	public void Configure( JediNpcTemplate template, JediBotProfile profile ) => Configure( template, profile, giveWeapon: true );

	internal void Configure( JediNpcTemplate template, JediBotProfile profile, bool giveWeapon )
	{
		Profile = profile;
		ProfileId = profile.Id;
		ModelPath = profile.ModelPath;
		DisplayName = template.Name;
		Skill = template.Skill;
		Allegiance = template.Disposition;
		SaberColor = template.SaberColor ?? (Allegiance == JediNpcDisposition.Hostile ? JediSaberColor.Red : JediSaberColor.Blue);
		Faction = Allegiance == JediNpcDisposition.Hostile ? Factions.Enemy : Allegiance == JediNpcDisposition.Friendly ? Factions.Ally : Factions.Citizen;
		MaxHealth = 100;
		Health = 125;
		EyeHeight = 60 * BodyScale; // DEFAULT_MAXS_2 - DEFAULT_MINS_2 - 4, measured from feet.
		SpeedVariation = 0;
		if ( giveWeapon )
			WeaponChoices = [GameObject.GetPrefab( JediWeapons.Get( template.Weapon ).PrefabPath.Insert( 0, "mount://jediacademy/" ) )];
	}
	protected override async Task OnLoad()
	{
		await base.OnLoad();
		var mount = await Sandbox.Mounting.Directory.Mount( "jediacademy" ) as JediAcademyMount;
		if ( ModelPath?.StartsWith( "mount://jk2/", StringComparison.Ordinal ) == true )
			await Sandbox.Mounting.Directory.Mount( "jk2" );
		if ( !IsValid )
			return;
		Profile ??= JediBotCatalog.Load( mount ).FirstOrDefault( p => p.Id == ProfileId );
		if ( Profile == null && ProfileId?.StartsWith( "preset_", StringComparison.Ordinal ) == true && ModelPath?.Split( '/' ) is { Length: >= 2 } modelParts )
			Profile = JediNpcPreset.FallbackProfile( ProfileId, DisplayName, modelParts[^2] );
		if ( Renderer.IsValid() && !string.IsNullOrEmpty( ModelPath ) )
			Renderer.Model = Model.Load( ModelPath );
	}
	protected override void OnStart()
	{
		if ( Networking.IsHost && !string.IsNullOrEmpty( FixedWeaponPath ) )
			ArmWith( GameObject.GetPrefab( FixedWeaponPath ) );
		base.OnStart();
		MaxHealth = 100;
		yaw = WorldRotation.Angles().yaw;
		lastPosition = WorldPosition;
		if ( Animation.IsValid() )
		{
			Animation.TurnsBody = false;
			Animation.EnableFootstepSounds = false;
		}
		if ( Movement.IsValid() )
		{
			Movement.WalkSpeed = HasSinglePlayerMovement ? SinglePlayerMovement.Walk : 125;
			Movement.RunSpeed = CombatSpeed;
			Movement.TurnSpeed = 0;
		}
		if ( GetComponent<NavMeshAgent>() is { } agent && HasSinglePlayerMovement )
			agent.MaxSpeed = CombatSpeed;
		if ( Weapon.IsValid() )
			Weapon.HoldBone = "rhand";
		if ( Weapon is JediSaberWeapon saber )
		{
			if ( Networking.IsHost && RandomSaber )
				SaberColor = RandomJediSaberColor();
			saber.BladeColor = SaberColor;
			saber.Style = Skill < 3 ? JediSaberStyle.Fast : Skill < 5 ? JediSaberStyle.Medium : JediSaberStyle.Strong;
		}
	}
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || Health <= 100 )
			return;
		overhealSeconds += Time.Delta;
		if ( overhealSeconds >= 1 )
		{
			int amount = (int)overhealSeconds;
			Health = Math.Max( 100, Health - amount );
			overhealSeconds -= amount;
		}
	}
	protected override void OnCarryStopped( GameObject carrier )
	{
		base.OnCarryStopped( carrier );
		yaw = WorldRotation.Angles().yaw;
		yawSpeed = pitchSpeed = 0;
		lastPosition = WorldPosition;
		BotVelocity = Vector3.Zero;
	}
	internal bool IsKnockedDown => Renderer.IsValid() &&
		Renderer.GetComponent<ModelPhysics>() is { Enabled: true } physics && physics.Renderer == Renderer;

	protected override void Think() => SimulateCombat( Time.Delta );

	public void SimulateCombat( float dt )
	{
		if ( !Networking.IsHost || Health <= 0 || Profile == null || !NpcConVars.Enabled || dt <= 0 || !float.IsFinite( dt ) )
			return;
		// The native carry/airborne controller owns position and rotation until we land.
		if ( PhysicsCarrier.IsValid() || IsAirborne || IsKnockedDown )
		{
			creatureAttackTarget = null;
			ReleaseRancorVictim();
			BotVelocity = Vector3.Zero;
			lastPosition = WorldPosition;
			return;
		}
		dt = Math.Min( dt, .1f );
		CorrectGroundPenetration();
		clock += dt;
		BotVelocity = (WorldPosition - lastPosition) / dt;
		lastPosition = WorldPosition;
		if ( UpdateCreatureAttack() )
			return;
		if ( IsPassiveDroid && clock < droidFleeUntil && Movement is NavigationLayer fleeNavigation )
		{
			FleeFromHit( fleeNavigation, dt );
			return;
		}
		if ( IsPassiveDroid || !ValidEnemy( enemy ) || IsSquadmate( enemy ) )
			enemy = null;
		if ( clock >= nextScan )
		{
			nextScan = clock + .1f;
			var found = IsPassiveDroid ? null : FindEnemy();
			if ( found.IsValid() && found != enemy )
			{
				AcquireEnemy( found );
			}
		}
		Engaged = enemy.IsValid();

		if ( !Engaged || (!Weapon.IsValid() && InnateAttack == JediNpcAttack.None) )
		{
			Charging = false;
			defending = false;
			if ( Movement is FlyingLayer flight )
				HoverAtSpawn( flight );
			else
				SearchForEnemies( dt );
			return;
		}
		Vector3 point = JediAimPoint( enemy );
		bool visible = Visible( enemy, point );
		if ( visible )
		{
			lastSeen = clock;
			lastKnownPoint = point;
			lastKnownPosition = enemy.WorldPosition;
		}
		else
			point = lastKnownPoint;
		if ( clock - lastSeen > 10 )
		{
			enemy = null;
			Engaged = false;
			Movement?.Stop();
			return;
		}
		float distance = EyePosition.Distance( point );
		if ( Movement is FlyingLayer combatFlight )
			FlyForCombat( combatFlight, point, visible );
		else
			MoveForCombat( point, distance, visible, dt );
		if ( Weapon is not JediWeapon weapon || !weapon.IsActive )
		{
			TryInnateAttack( point, visible, dt );
			return;
		}
		var velocity = visible ? TargetVelocity( enemy ) : Vector3.Zero;
		var targetAngles = Rotation.LookAt( point - EyePosition ).Angles();
		var aimPoint = visible && Profile.Accuracy / Skill <= 8 ? JediBotCombat.LeadPoint( point, velocity, distance, weapon.WeaponId ) : point;
		var goal = Rotation.LookAt( aimPoint - EyePosition ).Angles();
		if ( clock >= nextOffset )
		{
			float error = JediBotCombat.AimError( Profile.Accuracy, Skill, Profile.PerfectAim, velocity.LengthSquared > .01f, BotVelocity.LengthSquared > .01f );
			float Offset()
			{
				int n = (int)error;
				return n < 1 ? 0 : Game.Random.Int( 0, n - 1 ) * (Game.Random.Int( 0, 9 ) <= 5 ? 1 : -1);
			}
			yawOffset = Offset();
			pitchOffset = Offset();
			nextOffset = error < 1 ? clock : clock + Game.Random.Int( 200, 699 ) / 1000f;
		}
		float factor = visible ? JediBotCombat.CombatTurnFactor( Profile.CombatTurnSpeed, Skill ) : Profile.TurnSpeed;
		yaw = JediBotCombat.TurnAxis( yaw, goal.yaw + yawOffset, ref yawSpeed, factor, Profile.MaxTurn, dt );
		pitch = JediBotCombat.TurnAxis( pitch, goal.pitch + pitchOffset, ref pitchSpeed, factor, Profile.MaxTurn, dt );
		AimPitch = pitch;
		WorldRotation = Rotation.FromYaw( yaw );
		Animation?.SetLookTarget( point );
		if ( weapon is JediSaberWeapon forceSaber &&
			(forceSaber.SaberInFlight || (ForceEnabled && visible &&
				(forceSaber.TryNpcSaberThrow( point ) || forceSaber.TryNpcForce( this, enemy, point )))) )
			return;
		if ( (weapon is JediSaberWeapon && (distance > 128 || (defending && JediBotCombat.Blockable( EnemyWeapon )))) || !visible || clock - acquired < Profile.ReactionMilliseconds( Skill ) / 1000f || !JediBotCombat.InFireCone( new Angles( pitch, yaw, 0 ), targetAngles, weapon.WeaponId, distance, Charging ) )
			return;
		if ( Charging && chargingWeapon != weapon.WeaponId )
		{
			Charging = false;
			chargeUntil = 0;
		}
		bool secondary = Charging ? chargingSecondary : JediBotCombat.Secondary( weapon.WeaponId, distance );
		if ( weapon.Definition.Charges( secondary ) )
		{
			if ( !Charging )
			{
				Charging = true;
				chargingWeapon = weapon.WeaponId;
				chargingSecondary = secondary;
				chargeDuration = Game.Random.Float( .5f, 1 );
				chargeUntil = clock + chargeDuration;
			}
			if ( clock < chargeUntil )
				return;
		}
		var ray = new Ray( EyePosition, Rotation.From( pitch, yaw, 0 ).Forward );
		// Original CheckForFriendInLOF uses a 6-unit box over 2048 units, including teammates.
		var line = Scene.Trace.Box( new BBox( new Vector3( -3 ), new Vector3( 3 ) ), ray.Position, ray.Position + ray.Forward * 2048 ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "jedi_projectile", "viewmodel" ).Run();
		var hitActor = line.GameObject?.GetComponentInParent<BaseNpc>()?.GameObject ?? line.GameObject?.GetComponentInParent<PlayerController>()?.GameObject;
		if ( ShouldAvoidShooting( hitActor ) )
			return;
		float chargedSeconds = Charging ? Math.Clamp( clock - chargeUntil + chargeDuration, 0, 3 ) : 0;
		if ( weapon.TryFire( ray, secondary, chargedSeconds ) )
		{
			ShotsFired++;
			if ( weapon.WeaponId == JediWeaponId.Thermal )
				thermalThrowUntil = clock + ThermalThrowDuration;
			Charging = false;
			chargeUntil = 0;
		}
	}
	internal bool ShouldAvoidShooting( GameObject actor )
	{
		if ( !actor.IsValid() || actor == GameObject || TargetHealth( actor ) <= 0 )
			return false;
		if ( IsSquadmate( actor ) )
			return true;
		return !AttacksOtherSpecies && actor != enemy && GetDisposition( actor ) != Disposition.Hostile;
	}

	private string Species => Profile?.Model switch
	{
		"mutant_rancor" => "rancor",
		_ => Profile?.Model
	};

	private bool IsSquadmate( GameObject actor )
	{
		if ( !actor.IsValid() || actor.GetComponent<JediNpc>() is not { } bot )
			return false;
		if ( AttacksOtherSpecies || bot.AttacksOtherSpecies )
			return Species is { } species && species == bot.Species;
		return bot.Allegiance == Allegiance;
	}

	private static Vector3 JediAimPoint( GameObject target ) => target.GetComponent<PlayerController>()?.EyePosition ?? target.GetComponent<BaseNpc>()?.EyePosition ?? target.WorldPosition;
	private static float TargetHealth( GameObject target ) => target.GetComponents<IDamageable>().FirstOrDefault( d => d.MaxHealth > 0 )?.Health ?? 100;
	private bool ValidEnemy( GameObject target )
	{
		if ( !target.IsValid() || target == GameObject )
			return false;
		if ( target.GetComponent<BaseNpc>() is { } npc )
			return npc.Health > 0;
		if ( target.GetComponent<PlayerController>() != null )
			return !NpcConVars.NoTarget && TargetHealth( target ) > 0;
		return false;
	}
	private GameObject FindEnemy()
	{
		GameObject closest = null;
		float best = enemy.IsValid() ? EyePosition.Distance( JediAimPoint( enemy ) ) - 128 : 8192;
		foreach ( var target in Scene.GetAllComponents<Component.IDamageable>().OfType<Component>().Select( c => c.GameObject ).Distinct() )
		{
			if ( !ValidEnemy( target ) || IsSquadmate( target ) || (!AttacksOtherSpecies && target != aggressor && (Allegiance == JediNpcDisposition.Neutral || GetDisposition( target ) != Disposition.Hostile)) )
				continue;
			var point = JediAimPoint( target );
			float distance = EyePosition.Distance( point );
			if ( distance >= best )
				continue;
			var targetAngles = Rotation.LookAt( point - EyePosition ).Angles();
			if ( target != aggressor && !JediBotCombat.InSightCone( new Angles( pitch, yaw, 0 ), targetAngles ) && !JediBotAwareness.CanHear( target, distance ) )
				continue;
			if ( !Visible( target, point ) )
				continue;
			best = distance;
			closest = target;
		}
		return closest;
	}
	private bool Visible( GameObject target, Vector3 point )
	{
		var hit = Scene.Trace.Ray( EyePosition, point ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "jedi_projectile", "viewmodel" ).Run();
		return !hit.Hit || hit.GameObject == target || hit.GameObject?.GetComponentInParent<BaseNpc>()?.GameObject == target || hit.GameObject?.GetComponentInParent<PlayerController>()?.GameObject == target;
	}
	public static Vector3 TargetVelocity( GameObject target ) => target?.GetComponent<PlayerController>()?.Velocity ?? target?.GetComponent<JediNpc>()?.BotVelocity ?? target?.GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero;

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		ReleaseRancorVictim();
		PlayDroidDeath();
		base.OnDeath( death );
	}

	protected override void OnDisabled()
	{
		ReleaseRancorVictim();
		base.OnDisabled();
	}

	protected override void OnDamaging( Component.IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		float absorbed = Math.Min( Armor, MathF.Ceiling( e.AcceptedDamage * .66f ) );
		Armor -= (int)absorbed;
		e.AcceptedDamage -= absorbed;
	}
	protected override void OnDamaged( Component.IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		if ( e.AcceptedDamage > 0 && Health > 0 )
			PlayDroidPain();
		var attacker = e.DamageInfo.Attacker;
		if ( IsPassiveDroid && Profile?.Model is ("r2d2" or "r5d2" or "protocol" or "mouse") &&
			e.AcceptedDamage > 0 && attacker.IsValid() && attacker != GameObject && !IsSquadmate( attacker ) )
		{
			droidFleeFrom = attacker.WorldPosition;
			droidFleeUntil = clock + 2;
			hasSearchGoal = false;
			navAttempted = false;
			return;
		}
		if ( !IsPassiveDroid && ValidEnemy( attacker ) && !IsSquadmate( attacker ) && (AttacksOtherSpecies || attacker.GetComponent<JediNpc>() is { AttacksOtherSpecies: true } || Allegiance == JediNpcDisposition.Neutral || GetDisposition( attacker ) == Disposition.Hostile) )
		{
			aggressor = attacker;
			if ( !ValidEnemy( enemy ) )
				AcquireEnemy( attacker );
		}
	}
}
