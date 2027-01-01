namespace IdTech3.jedi;

public sealed partial class JediSaberWeapon
{
	private const float ThrowCost = 8;
	private const float BotThrowRange = 800;
	private TimeUntil nextNpcSaberThrow;
	private Transform? npcThrowHand;

	internal void SetNpcSaberHand( Transform hand )
	{
		npcThrowHand = hand;
		if ( WorldModel.IsValid() )
			WorldModel.WorldTransform = SaberInFlight ? ThrownHilt : hand;
	}

	internal bool TryNpcSaberThrow( Vector3 target )
	{
		if ( Holder is not JediNpc npc || nextNpcSaberThrow > 0 )
			return false;

		var offset = target - npc.EyePosition;
		if ( offset.Length is <= 128 or >= BotThrowRange )
			return false;

		var facing = new Angles( npc.AimPitch, npc.WorldRotation.Angles().yaw, 0 );
		var aimError = Rotation.LookAt( offset ).Angles() - facing;
		if ( Math.Abs( (aimError.yaw + 540) % 360 - 180 ) > 15 ||
			Math.Abs( (aimError.pitch + 540) % 360 - 180 ) > 15 )
			return false;

		return BeginSaberThrow( facing, npcThrowHand ?? HiltPose( new Transform( npc.EyePosition, facing.ToRotation() ) ) );
	}
	[Sync( SyncFlags.FromHost )] public bool SaberInFlight { get; private set; }
	[Sync( SyncFlags.FromHost )] private Transform ThrownHilt { get; set; }
	private readonly HashSet<Component.IDamageable> throwHits = new();
	private Vector3 throwDirection;
	private Rotation throwRotation;
	private float throwAge, nextThrowGuidance, returnDuration, throwSpeed;
	private bool throwInputHeld, throwReleased;
	private TimeUntil nextSaberThrow;
	private Vector3 throwBladeAxis;
	[Sync( SyncFlags.FromHost )] private bool ThrowReturning { get; set; }
	internal bool SaberSpinning => SaberInFlight && (!ThrowReturning || SaberData?.ReturnDamage == true);
	[Sync( SyncFlags.FromHost )] private TimeSince ThrowPoseAge { get; set; }
	[Rpc.Host( NetFlags.OwnerOnly )]
	private void RequestSaberThrow()
	{
		if ( Owner is { IsValid: true } owner )
			BeginSaberThrow( owner.EyeAngles, ThrowHand( owner ) );
	}

	private bool BeginSaberThrow( Angles angles, Transform hand )
	{
		if ( SaberInFlight || nextSaberThrow > 0 || !CanSpendForce( ThrowCost ) || !Ignited || ForcePushPose > 0 )
			return false;
		EnsureSampling();
		if ( bladeBolt == null )
			return false;

		throwDirection = angles.ToRotation().Forward;

		// Rotate from the actual emitter axis; mounted hilts do not share the engine's forward axis.
		var blade = bladeBolt.Evaluate( index => hiltModel.GetBoneTransform( index ) );
		throwBladeAxis = -(blade.Rotation * GhoulCharacter.ModelRotation).Forward;
		var sideways = Rotation.FromYaw( angles.yaw ).Right;
		throwRotation = Rotation.LookAt( sideways ) * Rotation.LookAt( throwBladeAxis ).Inverse;
		ThrownHilt = new Transform( hand.Position, throwRotation );
		throwAge = returnDuration = nextThrowGuidance = 0;
		throwSpeed = 400;
		throwReleased = false;
		ThrowReturning = false;
		ThrowPoseAge = 0;
		throwHits.Clear();
		SaberInFlight = true;
		SpendForce( ThrowCost );
		JediBotAwareness.ReportShot( Attacker );
		SaberSound( "sound/weapons/saber/saberhup1.wav", ThrownHilt.Position );
		return true;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ReleaseSaberThrow()
	{
		if ( SaberInFlight && IsHeld && IsActive )
			throwReleased = true;
	}

	private Transform ThrowHand( PlayerController owner ) =>
		hasPlayerHilt ? playerHilt : HiltPose( new Transform( owner.EyePosition, Rotation.From( owner.EyeAngles ) ) );

	private void SimulateSaberThrow( float dt )
	{
		if ( !SaberInFlight )
			return;
		throwAge += dt;
		if ( !IsHeld || !IsActive || !Attacker.IsValid() )
		{
			SaberInFlight = false;
			return;
		}

		Vector3 eye, hand;
		Angles angles;
		if ( Holder is JediNpc npc )
		{
			eye = npc.EyePosition;
			angles = new Angles( npc.AimPitch, npc.WorldRotation.Angles().yaw, 0 );
			hand = (npcThrowHand ?? HiltPose( new Transform( eye, angles.ToRotation() ) )).Position;
			float enemyDistance = npc.Enemy.IsValid() ? eye.Distance( npc.Enemy.WorldPosition ) : 0;
			throwReleased = enemyDistance <= 300 || enemyDistance >= BotThrowRange;
		}
		else if ( Owner is { IsValid: true } owner )
		{
			eye = owner.EyePosition;
			angles = owner.EyeAngles;
			hand = ThrowHand( owner ).Position;
		}
		else
		{
			SaberInFlight = false;
			return;
		}

		var current = ThrownHilt.Position;
		var toHand = hand - current;
		float handDistance = toHand.Length;

		// Academy MP rank 3 updates the aim trace every 100 ms while alternate fire is held.
		if ( !ThrowReturning )
		{
			ThrowReturning = throwAge >= 6 || (throwReleased && throwAge >= .5f) ||
				current.Distance( Attacker.WorldPosition ) >= 2100;
			if ( !ThrowReturning && throwAge >= nextThrowGuidance )
			{
				var forward = angles.ToRotation().Forward;
				var aim = Scene.Trace.Ray( eye, eye + forward * 4096 )
					.IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "trigger", "viewmodel", "jedi_projectile" ).Run();
				var offset = aim.EndPosition - current;
				throwDirection = offset.Length > 1 ? offset.Normal : forward;
				nextThrowGuidance = throwAge + .1f;
				throwSpeed = 500;
			}
		}

		float speed = throwSpeed;
		if ( ThrowReturning )
		{
			returnDuration += dt;
			speed = handDistance < 64 ? 700 : handDistance < 128 ? 750 : handDistance < 256 ? 800 : 900;
			if ( handDistance <= Math.Max( 20, speed * dt ) || returnDuration >= 4 )
			{
				SaberInFlight = false;
				nextSaberThrow = .3f;
				if ( Holder is JediNpc )
					nextNpcSaberThrow = Game.Random.Float( 4, 10 );
				return;
			}
		}

		float distance = speed * dt;
		var direction = ThrowReturning ? toHand.Normal : throwDirection;
		var next = current + direction * distance;
		var hit = TraceSaberThrow( current, next );
		var position = hit.Hit ? hit.EndPosition + hit.Normal * .5f : next;
		if ( hit.Hit )
			ThrowReturning = true;
		// Academy MP pulls ordinary hilts back handle-first. returnDamage hilts keep spinning.
		var rotation = SaberSpinning
			? Rotation.FromAxis( Vector3.Up, throwAge * 800 ) * throwRotation
			: Rotation.LookAt( (position - hand).Normal ) * Rotation.LookAt( throwBladeAxis ).Inverse;
		ThrownHilt = new Transform( position, rotation );
		if ( GetBlade( out var start, out var end ) )
			TraceSaberThrow( start, end );
	}

	private SceneTraceResult TraceSaberThrow( Vector3 start, Vector3 end )
	{
		var hit = Scene.Trace.Ray( start, end ).Radius( 2 ).UseHitboxes()
			.IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "viewmodel", "jedi_projectile" ).Run();
		if ( !hit.Hit )
			return hit;
		var victim = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
		if ( victim != null && throwHits.Add( victim ) )
		{
			var defender = hit.GameObject.GetComponentInParent<JediNpc>()?.Weapon as JediSaberWeapon
				?? hit.GameObject.GetComponentInParent<BaseInventoryComponent>()?.ActiveItem as JediSaberWeapon;
			bool blocked = defender?.CanGuard( start ) == true;
			if ( blocked )
				defender.PresentGuard( hit.EndPosition );
			else
				BaseCombatWeapon.ShootBullet( hit, 30, 30, Attacker, GameObject, new TagSet { "jedi", "saber", "slash" }, false );
			SaberImpact( hit.EndPosition, hit.Normal, !blocked, blocked );
		}
		return hit;
	}
}
