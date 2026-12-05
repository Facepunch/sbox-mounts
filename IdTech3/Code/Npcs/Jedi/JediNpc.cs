using Sandbox.Npcs;


namespace IdTech3.jedi;

/// <summary>Native NPC lifecycle with a host-side Jedi Academy MP aiming and combat brain.</summary>
[Title( "Jedi Academy MP Bot" ), Category( "Jedi Academy" )]
public sealed partial class JediNpc : BaseCombatNpc
{
	[Property, Sync, Title( "Search and Destroy" )] public bool SearchAndDestroy { get; set; } = true;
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
	public bool ForceEnabled => Weapon is JediSaberWeapon;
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
	public Vector3 BotVelocity
	{
		get; private set;
	}
	public const float VisualGroundClearance = 2;
	public static readonly BBox Hull = new( new Vector3( -15, -15, 0 ), new Vector3( 15, 15, 64 ) );

	public void Configure( JediNpcTemplate template, JediBotProfile profile )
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
		EyeHeight = 60; // DEFAULT_MAXS_2 - DEFAULT_MINS_2 - 4, measured from feet.
		SpeedVariation = 0;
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
			Movement.WalkSpeed = 125;
			Movement.RunSpeed = 250;
			Movement.TurnSpeed = 0;
		}
		if ( Weapon.IsValid() )
			Weapon.HoldBone = "rhand";
		if ( Weapon is JediSaberWeapon saber )
		{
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
			BotVelocity = Vector3.Zero;
			lastPosition = WorldPosition;
			return;
		}
		dt = Math.Min( dt, .1f );
		CorrectGroundPenetration();
		clock += dt;
		BotVelocity = (WorldPosition - lastPosition) / dt;
		lastPosition = WorldPosition;
		if ( !ValidEnemy( enemy ) || IsSquadmate( enemy ) )
			enemy = null;
		if ( clock >= nextScan )
		{
			nextScan = clock + .1f;
			var found = FindEnemy();
			if ( found.IsValid() && found != enemy )
			{
				AcquireEnemy( found );
			}
		}
		Engaged = enemy.IsValid();

		if ( !Engaged )
		{
			charging = false;
			defending = false;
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
		MoveForCombat( point, distance, visible, dt );
		if ( Weapon is not JediWeapon weapon || !weapon.IsActive )
			return;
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
			(forceSaber.SaberInFlight || (visible &&
				(forceSaber.TryNpcSaberThrow( point ) || forceSaber.TryNpcForce( this, enemy, point )))) )
			return;
		if ( (weapon is JediSaberWeapon && (distance > 128 || (defending && JediBotCombat.Blockable( EnemyWeapon )))) || !visible || clock - acquired < Profile.ReactionMilliseconds( Skill ) / 1000f || !JediBotCombat.InFireCone( new Angles( pitch, yaw, 0 ), targetAngles, weapon.WeaponId, distance, charging ) )
			return;
		if ( charging && chargingWeapon != weapon.WeaponId )
		{
			charging = false;
			chargeUntil = 0;
		}
		bool secondary = charging ? chargingSecondary : JediBotCombat.Secondary( weapon.WeaponId, distance );
		if ( weapon.Definition.Charges( secondary ) )
		{
			if ( !charging )
			{
				charging = true;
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
		float chargedSeconds = charging ? Math.Clamp( clock - chargeUntil + chargeDuration, 0, 3 ) : 0;
		if ( weapon.TryFire( ray, secondary, chargedSeconds ) )
		{
			ShotsFired++;
			charging = false;
			chargeUntil = 0;
		}
	}
	internal bool ShouldAvoidShooting( GameObject actor )
	{
		if ( !actor.IsValid() || actor == GameObject || TargetHealth( actor ) <= 0 )
			return false;
		if ( IsSquadmate( actor ) )
			return true;
		return actor != enemy && GetDisposition( actor ) != Disposition.Hostile;
	}

	private bool IsSquadmate( GameObject actor ) =>
		actor.IsValid() && actor.GetComponent<JediNpc>() is { } bot && bot.Allegiance == Allegiance;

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
			if ( !ValidEnemy( target ) || IsSquadmate( target ) || (target != aggressor && (Allegiance == JediNpcDisposition.Neutral || GetDisposition( target ) != Disposition.Hostile)) )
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
		var attacker = e.DamageInfo.Attacker;
		if ( ValidEnemy( attacker ) && !IsSquadmate( attacker ) && (Allegiance == JediNpcDisposition.Neutral || GetDisposition( attacker ) == Disposition.Hostile) )
		{
			aggressor = attacker;
			if ( !ValidEnemy( enemy ) )
				AcquireEnemy( attacker );
		}
	}
}
