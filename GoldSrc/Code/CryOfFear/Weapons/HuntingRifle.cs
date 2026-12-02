using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Hunting Rifle" ), Category( "Cry of Fear" )]
[WeaponPickup( "rifle", "rifle", 50, WeaponBucket.ShotgunOrPrecision, 2, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/rifle", Mount = "cof" )]
public sealed class HuntingRifle : IronSightWeapon
{
	const float ScopeTransitionTime = 0.25f;
	const float OpenTime = 0.66f;
	const float InsertContact = 0.3f;
	const float InsertInterval = 0.83f;
	const float CloseTime = 0.66f;
	const string CasingModel = "models/556shell.mdl";

	TimeUntil? _scopeAt, _casingAt, _scopeBoltAt, _insertAt, _closeAt;
	bool _scopeBoltOpen, _requestedClose;
	SkinnedModelRenderer _scopeRenderer;

	StudioWeaponView WeaponView => ViewModel?.GetComponent<StudioWeaponView>();

	protected override bool HasRifleStock => true;
	internal override float FirstDrawTime => 65f / 30;
	internal override bool AllowsFirstDraw => MapState.SoloCampaign;
	internal override string DeploySequence => IsFirstDraw ? "draw_first" : "draw";
	internal override string WorldModelPath => "police/models/weapons/rifle/p_rifle.mdl";
	internal override string ShotSound => "weapons_new/rifle/rifle_fire.wav";
	internal override string ShotSequence => "shoot1";
	internal override float? IdleAfterShot => PrimaryDelay;
	internal override string RaiseSightsSequence => "scope_to";
	internal override string LowerSightsSequence => "scope_from";
	internal override float ZoomFieldOfView => _scopeAt is null ? 30 : 85;
	internal override Vector2 PelletSpread => Vector2.One * (Zoomed ? 0.00873f : 0.08716f);
	internal override string ReloadSequence => "reload_start";
	internal override float IdleAfterReloadStart => OpenTime;
	internal override (string Name, float? Delay) IdleAnimation => ("idle", 1);
	internal override int PlayerMuzzleFlash => 1;

	public override Ray AimRay => Zoomed && Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		Handedness = WeaponHandedness.Both;
		DeployTime = 29f / 30;
		PrimaryAutomatic = false;
		PrimaryDelay = 1.66f;
		SecondaryDelay = ScopeTransitionTime;
		ClipMaxSize = 5;
		IncrementalReloading = true;
		CanCancelReload = false;
		ReloadStartTime = OpenTime + InsertContact;
		ReloadTime = InsertInterval;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 70, Range = 8192, Radius = 0 };
	}

	public override void SecondaryAttack()
	{
		SetScopeModel( false );
		Zoomed = !Zoomed;
		_scopeAt = Zoomed ? (TimeUntil)ScopeTransitionTime : null;
		_scopeBoltAt = null;
		WeaponView?.Play( Zoomed ? RaiseSightsSequence : LowerSightsSequence, idleAfter: ScopeTransitionTime );
		SetNextFire( ScopeTransitionTime );
	}

	public override void PrimaryAttack()
	{
		if ( !HasPrimaryAmmo() ) return;
		base.PrimaryAttack();
		SetNextFire( PrimaryDelay );
		if ( IsProxy || Owner is not { ThirdPerson: false } ) return;
		var recoil = Zoomed ? new Angles( -3, Game.Random.Int( -4, 4 ), 0 ) : new Angles( -4, Game.Random.Int( -9, 9 ), 0 );
		MeleeViewPunch.Apply( Scene.Camera, recoil );
		if ( !Zoomed ) return;
		_scopeBoltOpen = false;
		_scopeBoltAt = 0.66f;
	}

	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}
		PlaySample( "weapons_new/glock/weapon_fire_empty.wav" );
		WeaponView?.Play( "shoot_noshot", idleAfter: 0.25f );
		SetNextFire( 0.25f );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) _casingAt = 0.76f;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !_scopeRenderer.IsValid() || !_scopeRenderer.Enabled ) base.DrawCrosshair( painter, center );
	}

	protected override bool WantsPrimaryAttack() => !IsReloading && base.WantsPrimaryAttack();
	protected override bool WantsSecondaryAttack() => !IsReloading && base.WantsSecondaryAttack();

	protected override void Think()
	{
		base.Think();
		if ( IsReloading && Input.Pressed( "attack1" ) )
		{
			_requestedClose = true;
			RequestEarlyClose();
		}
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestEarlyClose()
	{
		if ( !IsActive || !IsReloading ) return;
		_requestedClose = true;
	}

	protected override void OnReloadStarted()
	{
		SetScopeModel( false );
		_scopeAt = _scopeBoltAt = null;
		_requestedClose = false;
		_insertAt = OpenTime;
		base.OnReloadStarted();
	}

	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		PlaySample( "weapons/rifle/rifle_insert.wav", pitch: Game.Random.Int( 90, 110 ) / 100f );
		_insertAt = InsertInterval - InsertContact;
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		_insertAt = null;
		if ( !IsActive ) return;
		var delay = _requestedClose ? 0 : InsertInterval - InsertContact;
		_closeAt = delay;
		SetNextFire( delay + CloseTime );
		_requestedClose = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive ) return;
		if ( _scopeAt is { } scope && scope <= 0 )
		{
			_scopeAt = null;
			SetScopeModel( Zoomed );
		}
		if ( _casingAt is { } casing && casing <= 0 )
		{
			_casingAt = null;
			EjectShells( 1, false, CasingModel );
		}
		if ( _scopeBoltAt is { } bolt && bolt <= 0 )
		{
			PlaySample( _scopeBoltOpen ? "weapons/rifle/rifle_cock_forward.wav" : "weapons/rifle/rifle_cock_back.wav" );
			_scopeBoltAt = _scopeBoltOpen ? null : (TimeUntil)0.33f;
			_scopeBoltOpen = !_scopeBoltOpen;
		}
		if ( _insertAt is { } insert && insert <= 0 )
		{
			_insertAt = null;
			if ( Networking.IsHost && _requestedClose && Clip1 > 0 ) CancelReload();
			else WeaponView?.Play( "reload_insert" );
		}
		if ( _closeAt is { } close && close <= 0 )
		{
			_closeAt = null;
			WeaponView?.Play( "reload_end", idleAfter: CloseTime );
		}
	}

	protected override void OnHolstered()
	{
		_scopeAt = _casingAt = _scopeBoltAt = _insertAt = _closeAt = null;
		_scopeRenderer = null;
		base.OnHolstered();
	}

	void SetScopeModel( bool scoped )
	{
		if ( !ViewModel.IsValid() ) return;
		if ( scoped && !_scopeRenderer.IsValid() )
		{
			var model = Model.Load( "mount://cof/cryoffear/models/weapons/rifle/v_rifle_scope.mdl.vmdl" );
			if ( model is not { IsError: false } ) return;
			var overlay = new GameObject( ViewModel, true, "Scope" );
			_scopeRenderer = overlay.AddComponent<SkinnedModelRenderer>();
			_scopeRenderer.Model = model;
			_scopeRenderer.RenderOptions.Game = false;
			_scopeRenderer.RenderOptions.Overlay = true;
		}
		if ( _scopeRenderer.IsValid() ) _scopeRenderer.Enabled = scoped;
		if ( WeaponView is { } view ) view.Renderer.RenderOptions.Overlay = !scoped;
	}
}
