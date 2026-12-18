namespace Source1.JabroniBrawl;

public sealed class ScopedKnife : MeleeWeapon
{
	const float SwingRange = 48;
	const float ScopedRange = 1000;
	const float SwingCycle = 0.16f;
	const float ScopedCycle = 0.2f;
	const float BackstabAngle = 72;
	const float BackstabDamage = 500;
	const string ZoomInEvent = "AE_WPN_ZOOMIN";
	const string ZoomOutEvent = "AE_WPN_ZOOMOUT";

	bool _aiming;
	bool _scopeVisible;
	TimeUntil _scopeChange;
	TimeUntil? _stabScopeOut;
	Texture _scopeTint;

	public ScopedKnife()
	{
		Range = SwingRange;
		Damage = 30;
		PrimaryDelay = SwingDelay = MissSwingDelay = SwingCycle;
		PrimaryAutomatic = true;
		PunchPitch = new( 2.5f, 3.7f );
		PunchYaw = new( -12, 12 );
		PunchResponse = PunchResponses.AddImpulse;
	}

	bool ShowScope => _scopeVisible && HasOwner && !Owner.ThirdPerson;

	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		_aiming = !_aiming;
		var clip = _aiming ? "zoomin" : "zoomout";
		var duration = Duration( clip, _aiming ? 0.8f : 2f / 3f );
		_scopeChange = duration * EventCycle( clip, _aiming ? ZoomInEvent : ZoomOutEvent, _aiming ? 35f / 48f : 1f / 40f );
		SetNextFire( duration );
		(WeaponModel as SourceViewModel)?.PlayMeleeSwing( clip );
	}

	public override void PrimaryAttack()
	{
		var aim = AimRay;
		var scoped = _aiming;
		var hit = scoped
			? Scene.Trace.Ray( aim, ScopedRange ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).Run()
			: TraceSwing( aim );
		var clip = scoped ? "zoomstab" : $"attack{Game.Random.Int( 1, 2 )}";
		MeleeSwingEffects( aim.Position, hit.EndPosition, alternate: scoped, playSound: !hit.Hit,
			clip: clip, missSound: "single_shot" );
		SetNextPrimaryFire( scoped ? ScopedCycle : SwingCycle );
		if ( scoped )
		{
			var duration = Duration( clip, 0.6f );
			_stabScopeOut = duration * EventCycle( clip, ZoomOutEvent, 1f / 18f );
			_scopeChange = duration * EventCycle( clip, ZoomInEvent, 17f / 18f );
		}

		if ( hit.Hit )
		{
			var target = hit.GameObject?.GetComponentInParent<IDamageable>();
			var damage = !scoped && IsBackstab( hit.GameObject ) ? BackstabDamage : Damage;
			MeleeHit( hit, damage, 25 * (scoped ? 1 : 10 ), target is null or Prop ? "melee_hit_world" : "melee_hit" );
		}

		if ( scoped ) KickView( new Angles( Game.Random.Float( -2, 2 ), -5, 0 ) );
		else KickView();
	}

	bool IsBackstab( GameObject victim )
	{
		if ( !victim.IsValid() || !HasOwner ) return false;
		var player = victim.GetComponentInParent<PlayerController>();
		var npc = victim.GetComponentInParent<CombatNpc>();
		if ( !player.IsValid() && !npc.IsValid() ) return false;
		var target = player.IsValid() ? player.GameObject : npc.GameObject;
		var direction = (target.WorldPosition - Owner.WorldPosition).WithZ( 0 );
		var yaw = player.IsValid() ? player.EyeAngles.yaw : target.WorldRotation.Angles().yaw;
		return System.MathF.Abs( Angles.NormalizeAngle( direction.EulerAngles.yaw - yaw ) ) < BackstabAngle;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _stabScopeOut is { } scopeOut && scopeOut <= 0 )
		{
			_scopeVisible = false;
			_stabScopeOut = null;
		}
		if ( _scopeChange <= 0 ) _scopeVisible = _aiming;
		if ( ViewModel.IsValid() ) ViewModel.Tags.Set( "sniper_scoped", ShowScope );
	}

	protected override void OnHolstered()
	{
		_aiming = _scopeVisible = false;
		_scopeChange = 0;
		_stabScopeOut = null;
		base.OnHolstered();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !ShowScope ) base.DrawCrosshair( painter, center );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !ShowScope || !Scene.Camera.IsValid() ) return;

		_scopeTint ??= Texture.Load( $"mount://{Mount.GameId}/materials/hud/scope_sniper_ul.vtf.vtex" );
		if ( !_scopeTint.IsValid() ) return;

		using var scope = painter.Scope();
		painter.BlendMode = BlendMode.Multiply;
		painter.Texture( _scopeTint, new Rect( Vector2.Zero, Scene.Camera.ScreenRect.Size ) );
	}

	float Duration( string clip, float fallback )
	{
		var duration = WeaponClips.Duration( Setup.ViewModel, clip );
		return duration > 0 ? duration : fallback;
	}

	float EventCycle( string clip, string name, float fallback )
		=> ModelSequences.Of( Setup.ViewModel ).Get( clip )?.Events.FirstOrDefault( e => e.Name == name )?.Cycle ?? fallback;
}
