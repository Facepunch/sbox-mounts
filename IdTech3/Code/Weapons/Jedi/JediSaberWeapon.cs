namespace IdTech3.jedi;

[Title( "Lightsaber" ), Description( "Primary: Attack | Secondary: Throw | R: Ignite | T: Style" )]
public sealed partial class JediSaberWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Saber;
	public GameObject Wielder => Attacker;
	[Property, Sync] public JediSaberStyle Style { get; set; } = JediSaberStyle.Medium;
	[Property, Sync] public JediSaberColor BladeColor { get; set; } = JediSaberColor.Blue;
	[Property, Sync] public string Hilt { get; set; } = "Kyle";
	[Property, Sync] public bool Ignited { get; set; } = true;
	[Sync]
	public int SwingNumber
	{
		get; private set;
	}
	[Sync]
	public int Cut
	{
		get; private set;
	}
	[Sync] public TimeSince SwingAge { get; private set; } = 10;
	[Sync] public float SwingDuration { get; private set; } = .6f;
	[Sync]
	public float StartDuration
	{
		get; private set;
	}
	[Sync]
	public float ReturnDuration
	{
		get; private set;
	}
	[Sync] private string SwingStartSequence { get; set; }
	[Sync] public JediSaberStyle SwingStyle { get; private set; } = JediSaberStyle.Medium;
	[Sync]
	private TimeUntil NextToggle
	{
		get; set;
	}
	public bool Attacking => SwingNumber > 0 && SwingAge >= 0 && SwingAge < SwingDuration;
	public bool SwingBusy => SwingNumber > 0 && SwingAge < SwingDuration + ReturnDuration;
	[Sync( SyncFlags.FromHost )] private TimeUntil GuardTime { get; set; }
	[Sync( SyncFlags.FromHost )] private int GuardDirection { get; set; }
	private const float GuardDuration = .22f;
	private const float BladeTransitionDuration = .42f;
	[Sync] private TimeUntil BladeTransitionTime { get; set; }
	private bool BladeTransitioning => BladeTransitionTime > 0;
	private bool ShowingGuard => IsHeld && IsActive && Ignited && !SaberInFlight && !Attacking && GuardTime > 0;
	private string GuardSequence => GuardDirection switch
	{
		1 => "both_p1_s1_bl",
		2 => "both_p1_s1_br",
		3 => "both_p1_s1_tl",
		4 => "both_p1_s1_tr",
		_ => "both_p1_s1_t_"
	};
	private void PresentGuard( Vector3 contact )
	{
		var facing = GuardRay;
		var local = Rotation.FromYaw( Rotation.LookAt( facing.Forward ).Angles().yaw ).Inverse * (contact - facing.Position);
		GuardDirection = MathF.Abs( local.y ) < 8 && local.z > -22
			? 0 : local.z < -24 ? (local.y >= 0 ? 1 : 2) : (local.y >= 0 ? 3 : 4);
		GuardTime = GuardDuration;
	}
	private string ReadySequence => !Ignited ? "both_stand1" : Style switch
	{
		JediSaberStyle.Fast => "both_saberfast_stance",
		JediSaberStyle.Strong => "both_saberslow_stance",
		_ => "both_stand2"
	};
	public string PoseSequence => RecoveringFromContact ? ContactSequence : ShowingGuard ? GuardSequence
		: SaberInFlight ? "both_saberpull" : ForcePushPose > 0 ? "both_forcepush"
		: BladeTransitioning ? (Ignited ? "both_stand1to2" : "both_stand2to1")
		: !SwingBusy ? ReadySequence : SwingAge < 0 ? SwingStartSequence
		: Attacking ? JediSaberRules.AttackSequence( SwingStyle, Cut ) : JediSaberRules.ReturnSequence( SwingStyle, Cut );
	public float PoseTime => RecoveringFromContact ? ContactDuration - ContactTime : ShowingGuard ? Math.Clamp( GuardDuration - GuardTime, 0, .05f )
		: SaberInFlight ? Math.Clamp( ThrowPoseAge, 0, .3f ) : ForcePushPose > 0 ? Math.Clamp( .6f - ForcePushPose, 0, .6f )
		: BladeTransitioning ? Math.Clamp( 1 - BladeTransitionTime / BladeTransitionDuration, 0, 1 ) * (Ignited ? .75f : 1f)
		: !SwingBusy ? 0 : SwingAge < 0 ? Math.Clamp( SwingAge + StartDuration, 0, StartDuration )
		: Attacking ? Math.Clamp( SwingAge, 0, SwingDuration ) : Math.Clamp( SwingAge - SwingDuration, 0, ReturnDuration );
	public JediSaberDefinition SaberData
	{
		get; private set;
	}
	private readonly HashSet<Component.IDamageable> swingHits = new();
	private Vector3 oldBase, oldTip;
	private bool hadBlade;
	private float idleClock;
	private const float ChainInputWindow = .15f;
	private (Ray Aim, int Cut)? queuedSwing;
	private int queuedSwingNumber;
	private int lastRequestedSwing;
	private bool CanQueueSwing => Attacking && SwingDuration - SwingAge <= ChainInputWindow;
	public override void Configure()
	{
		base.Configure();
		PreferredSlot = 0;
		GameObject.Tags.Add( "jedi_saber" );
		HoldType = "melee";
		SecondaryAutomatic = false;
	}
	protected override void OnControl()
	{
		UpdateForceInput();
		if ( throwInputHeld && !Input.Down( "attack2" ) )
		{
			throwInputHeld = false;
			ReleaseSaberThrow();
		}
		if ( Input.Pressed( "reload" ) )
			ToggleBlade();
		if ( !Input.Suppressed && !Mouse.Visible && Input.Keyboard.Pressed( "T" ) )
			ChangeStyle();
		base.OnControl();
	}

	public override void SecondaryAttack()
	{
		throwInputHeld = true;
		RequestSaberThrow();
	}

	internal bool FollowLocomotionTorso => !Ignited && !BladeTransitioning && !SwingBusy && !RecoveringFromContact && ForcePushPose <= 0;
	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ToggleBlade()
	{
		if ( !IsHeld || !IsActive || SwingBusy || RecoveringFromContact || SaberInFlight || NextToggle > 0 )
			return;
		Ignited = !Ignited;
		NextToggle = BladeTransitionTime = BladeTransitionDuration;
		hadBlade = false;
		// Each peer presents the synced ignition transition in OnUpdate.
	}
	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ChangeStyle()
	{
		if ( !IsHeld || !IsActive || SwingBusy || RecoveringFromContact || SaberInFlight || NextToggle > 0 )
			return;
		Style = (JediSaberStyle)((int)Style % 3 + 1);
		NextToggle = .2f;
	}
	// A saber is driven by view angles and input, not the third-person camera ray.
	// The gun launch RPC rejects camera origins >96 units from the eye.
	public override void PrimaryAttack()
	{
		if ( Owner is not { } player || !player.IsValid() )
			return;
		var move = Rotation.FromYaw( player.EyeTransform.Rotation.Angles().yaw ).Inverse * player.WishVelocity;
		if ( CanQueueSwing )
		{
			if ( lastRequestedSwing == SwingNumber )
				return;
			lastRequestedSwing = SwingNumber;
		}
		RequestPlayerSwing( JediSaberRules.SelectCut( move ) );
	}
	[Rpc.Host( NetFlags.OwnerOnly )]
	private void RequestPlayerSwing( int cut )
	{
		if ( cut < 0 || cut >= JediSaberRules.Cuts.Length || !Owner.IsValid() )
			return;
		BeginSwing( new Ray( Owner.EyePosition, Owner.EyeTransform.Forward ), cut );
	}
	public override bool CanPrimaryAttack() => IsHeld && IsActive && !SaberInFlight && !RecoveringFromContact && !BladeTransitioning && (CanQueueSwing || (!SwingBusy && NextPrimaryFire <= 0));
	public override bool TryFire( Ray ray, bool secondary = false, float chargedSeconds = 0 )
	{
		if ( secondary )
		{
			if ( !Networking.IsHost || !IsHeld || !IsActive || SwingBusy || RecoveringFromContact || SaberInFlight || NextToggle > 0 )
				return false;
			ToggleBlade();
			return true;
		}
		var move = Holder is PlayerController player ? Rotation.FromYaw( player.EyeTransform.Rotation.Angles().yaw ).Inverse * player.Velocity : Holder is JediNpc bot ? bot.WorldRotation.Inverse * bot.BotVelocity : Vector3.Zero;
		return BeginSwing( ray, JediSaberRules.SelectCut( move ) );
	}
	private bool BeginSwing( Ray ray, int cut, bool chaining = false )
	{
		if ( !Networking.IsHost || !IsHeld || !IsActive || SaberInFlight || ShowingGuard || RecoveringFromContact || BladeTransitioning || ForcePushPose > 0 || !ray.Position.IsFinite || !ray.Forward.IsFinite || ray.Forward.Length < .9f )
			return false;
		if ( !chaining && SwingBusy )
		{
			if ( CanQueueSwing )
			{
				queuedSwing = (ray, cut);
				queuedSwingNumber = SwingNumber;
			}
			return false;
		}
		EnsureSampling();
		if ( sampler == null )
			return false;
		float Duration( string clip )
		{
			if ( !sampler.CurrentSequence.SequenceNames.Contains( clip ) )
				return 0;
			sampler.CurrentSequence.Name = clip;
			float duration = sampler.CurrentSequence.Duration;
			return float.IsFinite( duration ) ? Math.Clamp( duration, .01f, 3 ) : 0;
		}
		var style = (JediSaberStyle)Math.Clamp( (int)Style, 1, 3 );
		float attack = Duration( JediSaberRules.AttackSequence( style, cut ) );
		if ( attack <= 0 )
			return false;
		var startSequence = chaining
			? JediSaberRules.ChainSequence( style, Cut, cut )
			: JediSaberRules.StartSequence( style, cut );
		float start = startSequence == null ? 0 : Duration( startSequence );
		if ( chaining && startSequence != null && start <= 0 )
			return false;
		float finish = Duration( JediSaberRules.ReturnSequence( style, cut ) );
		// No animation may leave a permanent input lock (including invalid clip durations).
		SwingStyle = style;
		Cut = cut;
		SwingDuration = attack;
		StartDuration = start;
		SwingStartSequence = startSequence;
		ReturnDuration = finish;
		SwingAge = -start;
		SwingNumber++;
		swingHits.Clear();
		hadBlade = false;
		Ignited = true;
		SetNextFire( start + attack + finish );
		JediBotAwareness.ReportShot( Attacker );
		SaberSound( $"sound/weapons/saber/saberhup{Game.Random.Int( 1, 9 )}.wav", ray.Position );
		return true;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		UpdatePlayerMode();
		if ( Networking.IsHost )
		{
			if ( Holder is JediNpc { IsKnockedDown: true } )
			{
				Ignited = false;
				SaberInFlight = false;
				queuedSwing = null;
				ContactTime = 0;
				hadBlade = false;
				return;
			}
			UpdateForceHost();
			SimulateSaberThrow( Time.Delta );
			SimulateBlade( Time.Delta );
			if ( queuedSwing is { } queued && !Attacking && SwingAge >= SwingDuration )
			{
				queuedSwing = null;
				if ( queuedSwingNumber == SwingNumber && SwingBusy )
					BeginSwing( queued.Aim, queued.Cut, chaining: true );
			}
		}
	}
	public void SimulateBlade( float dt )
	{
		if ( !Networking.IsHost || !IsHeld || !IsActive || !Ignited || SaberInFlight || RecoveringFromContact || !float.IsFinite( dt ) || dt <= 0 || !GetBlade( out var start, out var end ) )
		{
			hadBlade = false;
			return;
		}
		idleClock += dt;
		if ( Attacking )
		{
			if ( SwingAge / SwingDuration is > .12f and < .9f )
			{
				// Sample the swept blade between poses, not a camera ray or one hit at button press.
				int steps = hadBlade ? Math.Clamp( (int)MathF.Ceiling( Math.Max( start.Distance( oldBase ), end.Distance( oldTip ) ) / 3 ), 1, 32 ) : 1;
				var blades = CollectContactBlades( start, end );
				for ( int i = 1; i <= steps && Attacking; i++ )
					TraceBlade( hadBlade ? Vector3.Lerp( oldBase, start, i / (float)steps ) : start, hadBlade ? Vector3.Lerp( oldTip, end, i / (float)steps ) : end, false, blades );
			}
		}
		else if ( idleClock >= .1f )
		{
			idleClock = 0;
			TraceBlade( start, end, true );
		}
		oldBase = start;
		oldTip = end;
		hadBlade = true;
	}
	private void TraceBlade( Vector3 start, Vector3 end, bool idle, ContactBlade[] blades = null )
	{
		var hit = Scene.Trace.Ray( start, end ).Radius( 1 ).UseHitboxes().IgnoreGameObjectHierarchy( Attacker ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "viewmodel", "jedi_projectile" ).Run();
		if ( !idle && TryBladeContact( start, hit.Hit ? hit.EndPosition : end, blades ) )
			return;
		if ( !hit.Hit )
			return;
		var victim = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
		if ( victim == null )
		{
			if ( !idle && impactAge > .1f )
			{
				impactAge = 0;
				SaberImpact( hit.EndPosition, hit.Normal, false, false );
			}
			return;
		}
		if ( !idle && !swingHits.Add( victim ) )
			return;
		var defender = hit.GameObject.GetComponentInParent<JediNpc>()?.Weapon as JediSaberWeapon
			?? hit.GameObject.GetComponentInParent<BaseInventoryComponent>()?.ActiveItem as JediSaberWeapon;
		if ( defender != null && defender.CanGuard( start ) )
		{
			if ( !idle )
				ResolveBladeContact( defender, hit.EndPosition, hit.Normal );
			return;
		}
		float damage = idle ? 1 : JediSaberRules.Damage( SwingStyle, Math.Clamp( SwingAge / SwingDuration, 0, 1 ), defender != null );
		BaseCombatWeapon.ShootBullet( hit, damage, damage, Attacker, GameObject, new TagSet { "jedi", "saber", "slash" }, false );
		if ( !idle )
			SaberImpact( hit.EndPosition, hit.Normal, true, false );
	}
	private TimeSince impactAge = 10;
	private Ray GuardRay => Holder is JediNpc npc
		? new Ray( npc.EyePosition, Rotation.From( npc.AimPitch, npc.WorldRotation.Angles().yaw, 0 ).Forward )
		: Owner is { IsValid: true } owner ? new Ray( owner.EyePosition, owner.EyeAngles.ToRotation().Forward ) : AimRay;
	public bool CanGuard( Vector3 attackOrigin ) => IsHeld && IsActive && Ignited && !SaberInFlight && !Attacking && !RecoveringFromContact && (attackOrigin - GuardRay.Position).Normal.Dot( GuardRay.Forward ) > .3f;
	public bool TryDeflect( JediProjectile projectile, Vector3 from, Vector3 to, bool npcBodyContact = false )
	{
		if ( projectile.Attacker == Attacker || !CanGuard( from ) || projectile.Shot.Kind != JediShotKind.Bolt || projectile.Shot.SplashDamage > 0 || !GetBlade( out var a, out var b ) )
			return false;
		var near = JediSaberRules.Closest( (a + b) * .5f, from, to );
		if ( npcBodyContact && Holder is JediNpc )
			near = to;
		else if ( near.Distance( JediSaberRules.Closest( near, a, b ) ) > 16 )
			return false;
		var target = projectile.Attacker;
		var destination = target.IsValid() ? target.GetComponent<PlayerController>()?.EyePosition ?? target.GetComponent<Sandbox.Npcs.BaseNpc>()?.EyePosition ?? target.WorldPosition : near - projectile.Velocity;
		var direction = (destination - near).Normal;
		projectile.Velocity = direction * projectile.Velocity.Length;
		projectile.WorldPosition = near + direction * 3;
		projectile.Attacker = Attacker;
		projectile.Weapon = GameObject;
		projectile.HomingTarget = null;
		PresentGuard( near );
		PresentProjectileDeflection( near, -direction );
		return true;
	}
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void SaberSound( string path, Vector3 position ) => JediWeaponEffects.Sound( path, position );
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PresentProjectileDeflection( Vector3 position, Vector3 normal )
	{
		JediEffectPlayer.Play( Scene, "blaster/deflect", position, normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void SaberImpact( Vector3 position, Vector3 normal, bool flesh, bool block )
	{
		if ( block ) JediWeaponEffects.SaberClash( Scene, position );
		JediEffectPlayer.Play( Scene, block ? "saber/saber_block" : flesh ? "saber/saber_hit" : "saber/saber_cut", position, normal.Length > .1f ? normal : Vector3.Up );
		JediWeaponEffects.Sound( $"sound/weapons/saber/{(block ? "saberblock" : flesh ? "saberhit" : "saberhitwall")}{Game.Random.Int( 1, block ? 9 : 3 )}.wav", position );
	}
}
