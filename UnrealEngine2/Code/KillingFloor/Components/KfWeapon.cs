using Sandbox;
using System;
using System.Threading.Tasks;
using UnrealEngine2.KillingFloor.Weapons;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// One fire mode of a <see cref="KfWeapon"/>, copied from the Killing Floor fire class when the weapon prefab is built.
/// Distances are already in inches; damage is in KF hit points (players and Zeds use KF health values, so they stay 1:1).
/// </summary>
public sealed class KfFireMode
{
	[Property] public FireKind Kind { get; set; }
	[Property] public float FireRate { get; set; } = 0.5f;
	[Property] public float DamageMin { get; set; }
	[Property] public float DamageMax { get; set; }
	[Property] public float SpreadDegrees { get; set; }
	[Property] public int Pellets { get; set; } = 1;
	[Property] public int AmmoPerFire { get; set; } = 1;
	[Property] public bool Automatic { get; set; }
	[Property] public float Range { get; set; } = 1000;
	/// <summary>
	/// Seconds from the swing, injection or toss starting until it lands (KF's DamagedelayMin, InjectDelay, or the pipe
	/// bomb's ProjectileSpawnDelay).
	/// </summary>
	[Property] public float HitDelay { get; set; }
	/// <summary>Projectile modes show the engine's muzzle flash unless KF's fire class has none (the pipe bomb).</summary>
	[Property] public bool MuzzleFlash { get; set; } = true;
	[Property] public SoundEvent Sound { get; set; }
	/// <summary>Held fire (chainsaw, flamethrower): runs while the button is down, with start, loop and end sounds.</summary>
	[Property] public bool Continuous { get; set; }
	/// <summary>
	/// Plays <see cref="LoopSound"/> while the trigger is held and <see cref="EndSound"/> on release, instead of
	/// <see cref="Sound"/> per shot: held fire, and KF's automatic rifles and SMGs (<c>KFHighROFFire</c>).
	/// </summary>
	public bool LoopsWhileHeld => Continuous || LoopSound is not null;
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent LoopSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	/// <summary>Melee: a random 0 to this extra damage per hit (MaxAdditionalDamage).</summary>
	[Property] public float ExtraDamage { get; set; }
	/// <summary>Bullets that set Zeds alight (Trenchgun, incendiary MAC-10).</summary>
	[Property] public bool Burns { get; set; }
	/// <summary>The projectile spawned by projectile, flame and throw modes.</summary>
	[Property] public GameObject Projectile { get; set; }
	[Property] public bool UsesSecondaryAmmo { get; set; }
	/// <summary>
	/// The Husk gun's charge: holding the trigger charges the shot for up to this many seconds, and letting go fires it
	/// (KF's <c>HuskGunFire</c>). 0 fires on the press.
	/// </summary>
	[Property, Group( "Charge" )] public float MaxChargeTime { get; set; }
	/// <summary>Fired after less than a third of <see cref="MaxChargeTime"/>; <see cref="StrongProjectile"/> after two thirds.</summary>
	[Property, Group( "Charge" )] public GameObject WeakProjectile { get; set; }
	[Property, Group( "Charge" )] public GameObject StrongProjectile { get; set; }
	[Property, Group( "Charge" )] public SoundEvent ChargeSound { get; set; }
	[Property, Group( "Charge" )] public SoundEvent ChargedSound { get; set; }
	public bool Charges => MaxChargeTime > 0;
}

/// <summary>
/// A Killing Floor weapon. A single data-driven component covers every KF weapon: the prefab loader
/// (<see cref="Prefabs.KfWeaponPrefab"/>) copies the weapon's UnrealScript defaults into <see cref="Primary"/>
/// and <see cref="Secondary"/>, and <see cref="FireKind"/> picks the behaviour (bullets, pellets, projectiles,
/// melee swings, healing, welding).
/// <para>
/// Buttons follow KF: right mouse raises the iron sights on weapons that have them, and the alternate mode (M4/M7
/// grenade, medic dart, heavy melee swing) is on middle mouse. Weapons without sights keep alt fire on right mouse.
/// </para>
/// </summary>
[Title( "Killing Floor Weapon" )]
[Category( "Killing Floor" )]
[Icon( "sports_martial_arts" )]
public class KfWeapon : BaseCombatWeapon
{
	[Property, Group( "Killing Floor" )] public string ClassName { get; set; }
	/// <summary>
	/// KF's third-person animation set for this weapon (the attachment's <c>IdleWeaponAnim</c> without "Idle_", such as
	/// <c>AK47</c>): the clips a KF character holding it plays.
	/// </summary>
	[Property, Group( "Killing Floor" )] public string AnimSet { get; set; }
	[Property, Group( "Killing Floor" )] public KfFireMode Primary { get; set; } = new();
	[Property, Group( "Killing Floor" )] public KfFireMode Secondary { get; set; }
	[Property, Group( "Killing Floor" )] public bool HasAimingMode { get; set; }
	/// <summary>Health restored by the Med-Syringe (KF's HealBoostAmount).</summary>
	[Property, Group( "Killing Floor" )] public float HealAmount { get; set; } = 20;

	[Property, Group( "View" )] public Vector3 ViewOffset { get; set; }
	/// <summary>The horizontal field of view KF renders this weapon with (StandardDisplayFOV).</summary>
	[Property, Group( "View" )] public float DisplayFov { get; set; } = 90;
	/// <summary>The player's view FOV while aiming down the sights (PlayerIronSightFOV), or 0 to keep it.</summary>
	[Property, Group( "View" )] public float IronSightFov { get; set; }
	/// <summary>The weapon's own FOV while aiming (ZoomedDisplayFOV), or 0 to keep <see cref="DisplayFov"/>.</summary>
	[Property, Group( "View" )] public float ZoomedDisplayFov { get; set; }
	/// <summary>Seconds to raise or lower the sights (ZoomTime).</summary>
	[Property, Group( "View" )] public float ZoomTime { get; set; } = 0.25f;
	/// <summary>The tilt the gun passes through halfway up to the sights (ZoomInRotation), so raising them looks animated.</summary>
	[Property, Group( "View" )] public Angles ZoomInRotation { get; set; }
	[Property, Group( "View" )] public SoundEvent SelectSound { get; set; }
	/// <summary>Looped while the weapon is out and not firing (the chainsaw's idling motor).</summary>
	[Property, Group( "View" )] public SoundEvent IdleSound { get; set; }
	/// <summary>
	/// <see cref="IdleSound"/>'s volume, 0-1: the KF attachment's <c>SoundVolume</c> / 255. The chainsaw idles loudly
	/// (230); the buzzsaw bow's blade only hums (35).
	/// </summary>
	[Property, Group( "View" ), Range( 0, 1 )] public float IdleVolume { get; set; } = 1;
	/// <summary>
	/// KF's texture scope (<c>ZoomMat</c>: the M99's mil-dot and the crossbow's reticle). Once the sights are fully up,
	/// the view model is hidden and this is drawn over the screen, black either side of it, as KF's
	/// <c>KF_TextureScope</c> mode does. Null for weapons without one.
	/// </summary>
	[Property, Group( "View" )] public Texture ScopeOverlay { get; set; }
	[Property] public ModelRenderer PickupRenderer { get; set; }
	/// <summary>The pickup's collider. The prefab leaves it off so the spawn-menu thumbnail frames only the gun; it's turned on here.</summary>
	[Property] public Collider PickupCollider { get; set; }

	/// <summary>True while the iron sights are raised.</summary>
	[Sync] public bool IsAiming { get; private set; }
	/// <summary>True while held fire (<see cref="KfFireMode.Continuous"/>) runs: drives the looping fire clip and sound.</summary>
	[Sync] public bool IsStreaming { get; private set; }

	bool HasAltFire => Secondary is { Kind: not FireKind.None };
	float _aimBlend;
	bool _nextShotLeft;
	SoundHandle _loop, _intro;
	bool _wasStreaming;
	bool _scoped;
	const string ScopedTag = "kf_scoped";

	/// <summary>
	/// The alternate-fire button: middle mouse when right mouse is taken by the sights (KF's AltFire key), otherwise
	/// right mouse. Middle mouse is read as a raw key, since games name their actions differently.
	/// </summary>
	bool AltFireDown => HasAimingMode ? Input.Keyboard.Down( "mouse3" ) : Input.Down( "attack2" );
	bool AltFirePressed => HasAimingMode ? Input.Keyboard.Pressed( "mouse3" ) : Input.Pressed( "attack2" );

	protected override bool WantsSecondaryAttack() => HasAltFire && (Secondary.Automatic ? AltFireDown : AltFirePressed);

	/// <summary>
	/// Charged primary fire (the Husk gun) starts charging on the press and fires on the release, as KF's
	/// <c>bFireOnRelease</c> modes do. Follows Postal 2's held launchers (<c>Postal2/Components/LauncherWeapon.cs</c>).
	/// </summary>
	protected override bool WantsPrimaryAttack()
	{
		if ( Primary is not { Charges: true } ) return base.WantsPrimaryAttack();
		if ( Input.Down( "attack1" ) )
		{
			if ( _charging is null && NextPrimaryFire <= 0 && !IsReloading && (!UsesAmmo || HasPrimaryAmmo()) ) StartCharge();
			return false;
		}
		return _charging is not null;
	}

	TimeSince? _charging;
	SoundHandle _chargeSound;
	bool _fullyCharged;

	void StartCharge()
	{
		_charging = 0;
		_fullyCharged = false;
		PlayChargeSound( Primary.ChargeSound );
	}

	/// <summary>Seconds the current charge has been held, up to <see cref="KfFireMode.MaxChargeTime"/>; ends the charge.</summary>
	float EndCharge()
	{
		float held = _charging is { } charging ? MathF.Min( charging, Primary.MaxChargeTime ) : 0;
		_charging = null;
		if ( _chargeSound is { IsPlaying: true } ) _chargeSound.Stop( 0.1f );
		_chargeSound = null;
		return held;
	}

	void PlayChargeSound( SoundEvent sound )
	{
		if ( _chargeSound is { IsPlaying: true } ) _chargeSound.Stop( 0.1f );
		_chargeSound = sound is null || Application.IsDedicatedServer ? null : GameObject.PlaySound( sound );
	}

	/// <summary>Keeps the charge sounds going: the charge-up, then KF's charged loop once full (both loop in KF).</summary>
	void UpdateCharge()
	{
		if ( _charging is not { } charging ) return;
		if ( !IsHeld ) { EndCharge(); return; }
		bool full = charging >= Primary.MaxChargeTime;
		if ( full && !_fullyCharged ) { _fullyCharged = true; PlayChargeSound( Primary.ChargedSound ?? Primary.ChargeSound ); }
		else if ( _chargeSound is not { IsPlaying: true } ) PlayChargeSound( full ? Primary.ChargedSound ?? Primary.ChargeSound : Primary.ChargeSound );
		if ( _chargeSound.IsValid() ) _chargeSound.Position = WorldPosition;
	}

	protected override void OnAwake()
	{
		base.OnAwake();
		SyncPickupCollider();
	}

	/// <summary>
	/// The prefab ships the pickup collider off (to keep it out of the spawn-menu thumbnail's framing), so it's switched
	/// on here, but only while nobody holds the gun. An inventory clones weapons disabled, so OnAwake first runs on
	/// deploy, after the engine has already turned the held weapon's physics off; switching the box on then would leave
	/// it riding the holder's hand and fouling their movement (sliding on slopes). The engine may also have recorded the
	/// box as "was off" when it took the weapon in, in which case a drop wouldn't restore it, so this switches it back on.
	/// </summary>
	void SyncPickupCollider()
	{
		if ( PickupCollider.IsValid() && PickupCollider.Enabled == IsHeld ) PickupCollider.Enabled = !IsHeld;
	}

	protected override void OnControl()
	{
		IsAiming = HasAimingMode && !IsReloading && Input.Down( "attack2" );
		IsStreaming = Primary is { LoopsWhileHeld: true } && Input.Down( "attack1" ) && !IsReloading && (!UsesAmmo || HasPrimaryAmmo());
		SpreadScale = IsAiming ? 0.5f : 1f;
		base.OnControl();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( PickupRenderer.IsValid() ) PickupRenderer.Enabled = !IsHeld;
		SyncPickupCollider();
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "ironsights", IsAiming );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "b_firing", IsStreaming );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "b_charging", _charging is not null );
		UpdateLoopSounds();
		UpdateCharge();
		AutoReloadSingleRound();
		UpdateWorldModelShadow();
		_aimBlend = _aimBlend.Approach( IsAiming ? 1 : 0, Time.Delta / MathF.Max( ZoomTime, 0.05f ) );
		SetScoped( ScopeOverlay is not null && !IsProxy && IsAiming && _aimBlend >= 1 && ViewModel.IsValid() && ViewModel.Active );
	}

	/// <summary>
	/// Hides the view model while looking through the scope, the way the Sandbox game's sniper rifle does: its camera
	/// skips anything with <see cref="ScopedTag"/>.
	/// </summary>
	void SetScoped( bool scoped )
	{
		if ( _scoped == scoped ) return;
		_scoped = scoped;
		if ( ViewModel.IsValid() )
		{
			if ( scoped ) ViewModel.Tags.Add( ScopedTag );
			else ViewModel.Tags.Remove( ScopedTag );
		}
		if ( Scene?.Camera is { } camera )
		{
			if ( scoped ) camera.RenderExcludeTags.Add( ScopedTag );
			else camera.RenderExcludeTags.Remove( ScopedTag );
		}
	}

	/// <summary>Draws the scope overlay while scoped (<see cref="ScopeOverlay"/>); otherwise the normal crosshair.</summary>
	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( !_scoped )
		{
			base.DrawHud( painter, crosshair );
			return;
		}
		// KF's RenderOverlays: a square the height of the screen in the middle, and black either side of it.
		var size = Screen.Size;
		float side = MathF.Max( (size.x - size.y) / 2, 0 );
		using var scope = painter.Scope();
		painter.Fill = Color.Black;
		if ( side > 0 )
		{
			painter.Rect( new Rect( 0, 0, side, size.y ), default );
			painter.Rect( new Rect( size.x - side, 0, side, size.y ), default );
		}
		// Tinted black: the texture's soft edge fades from clear white to opaque black. UE2 blended in gamma space, where
		// it reads as a dark vignette; s&box blends in linear space, where the half-transparent grey shows as a pale ring.
		// The reticles are black, so a black tint keeps them and darkens the edge.
		painter.Texture( ScopeOverlay, new Rect( side, 0, size.y, size.y ), Color.Black, Sandbox.Rendering.FilterMode.Bilinear );
	}

	protected override void OnDisabled()
	{
		SetScoped( false );
		base.OnDisabled();
	}

	/// <summary>
	/// One-round weapons with their own reload clip reload as soon as the shot is done, as in KF, rather than waiting
	/// for the trigger to be pulled on an empty gun. Follows the Sandbox game's RPG (<c>RpgWeapon</c>). None of the stock
	/// weapons need it: the M99 and LAW reload inside their fire clip and have no magazine (<c>KfWeaponPrefabs</c>).
	/// </summary>
	/// <summary>
	/// The held third-person gun casts no shadow for its own player in first person. That player's body is hidden but
	/// the gun in its hands still threw a small shadow onto the floor just below the view model, which looked like a
	/// stray outline under the gun. Everyone else, and the player in third person, still sees the gun and its shadow.
	/// </summary>
	void UpdateWorldModelShadow()
	{
		if ( !WorldModel.IsValid() ) return;
		bool firstPerson = !IsProxy && Holder is PlayerController { ThirdPerson: false };
		var wanted = firstPerson ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.On;
		foreach ( var renderer in WorldModel.GetComponentsInChildren<ModelRenderer>( true ) )
			if ( renderer.RenderType != wanted ) renderer.RenderType = wanted;
	}

	void AutoReloadSingleRound()
	{
		if ( IsProxy || !IsHeld || !UsesClips || ClipMaxSize != 1 || Clip1 > 0 || IsReloading ) return;
		if ( NextPrimaryFire > 0 || !AutoReload || !CanReload() ) return;
		Reload();
	}

	/// <summary>
	/// Held fire sounds, played on every peer from <see cref="IsStreaming"/>: the start sound, then the loop until the
	/// button is released, then the end sound. Between bursts the chainsaw idles (<see cref="IdleSound"/>).
	/// Follows Postal 2's chainsaw and flamethrower (<c>Postal2/Components/Chainsaw.cs</c>, <c>Flamethrower.cs</c>).
	/// </summary>
	void UpdateLoopSounds()
	{
		if ( Application.IsDedicatedServer ) return;
		bool streaming = IsHeld && IsStreaming;
		if ( streaming != _wasStreaming )
		{
			_wasStreaming = streaming;
			StopLoop();
			if ( streaming && Primary.StartSound is not null ) _intro = GameObject.PlaySound( Primary.StartSound );
			else if ( !streaming && IsHeld && Primary?.EndSound is not null ) GameObject.PlaySound( Primary.EndSound );
		}
		// The loop starts once the start sound has finished (or straight away when there's none); otherwise it idles.
		var wanted = streaming ? (_intro is { IsPlaying: true } ? null : Primary.LoopSound) : IsHeld ? IdleSound : null;
		if ( wanted is null ) { StopLoop(); return; }
		if ( _loop is { IsPlaying: true } && _loopEvent == wanted )
		{
			_loop.Position = WorldPosition;
			return;
		}
		StopLoop();
		_loopEvent = wanted;
		_loop = GameObject.PlaySound( wanted );
		if ( wanted == IdleSound && _loop.IsValid() ) _loop.Volume *= IdleVolume;
	}

	SoundEvent _loopEvent;

	void StopLoop()
	{
		if ( _loop is { IsPlaying: true } ) _loop.Stop( 0.1f );
		_loop = null;
		_loopEvent = null;
	}

	/// <summary>KF's own hand bone: a KF character holding the weapon carries the KF mesh exactly where KF puts it.</summary>
	const string KfHandBone = "WeaponR_Bone";

	protected override void CreateWorldModel()
	{
		var bones = HolderRenderer?.Model?.Bones;
		if ( bones is null || bones.HasBone( HoldBone ) || !bones.HasBone( KfHandBone ) )
		{
			base.CreateWorldModel();
			// An s&box character's hand: nudge the KF mesh back and down to sit in the citizen's grip (Weapons/HoldPlacement.cs).
			if ( bones is not null && bones.HasBone( HoldBone ) && WorldModel.IsValid()
				&& WorldModel.Children.Find( c => c.Name == "Mesh" ) is { } mesh )
				mesh.LocalPosition += Weapons.HoldPlacement.CitizenNudge( HoldType );
			return;
		}
		var hold = HoldBone;
		HoldBone = KfHandBone;
		try { base.CreateWorldModel(); }
		finally { HoldBone = hold; }
	}

	protected override void OnHolstered()
	{
		EndCharge();
		SetScoped( false );
		IsStreaming = false;
		_wasStreaming = false;
		StopLoop();
		base.OnHolstered();
	}

	protected override void OnEquipped()
	{
		if ( SelectSound is not null && !Application.IsDedicatedServer ) GameObject.PlaySound( SelectSound );
		base.OnEquipped();
	}

	public override bool CanSecondaryAttack() => HasAltFire && NextSecondaryFire <= 0 && !IsReloading;

	public override void PrimaryAttack() => Fire( Primary, secondary: false );

	public override void SecondaryAttack()
	{
		if ( HasAltFire ) Fire( Secondary, secondary: true );
	}

	void Fire( KfFireMode mode, bool secondary )
	{
		if ( mode is null ) return;
		// A charged shot: how long it was held, from 0 to MaxChargeTime, or -1 for every other shot.
		float charge = !secondary && mode.Charges ? EndCharge() : -1;
		int cost = charge < 0 ? mode.AmmoPerFire : ChargeCost( mode, charge );
		if ( IsHeld && UsesAmmo && cost > 0 && mode.Kind is not (FireKind.Melee or FireKind.Heal or FireKind.Weld) )
		{
			bool paid = secondary && mode.UsesSecondaryAmmo ? TakeSecondaryAmmo( cost ) : secondary || TakePrimaryAmmo( cost );
			if ( !paid ) { DryFire(); return; }
		}
		// An NPC holder plays its own third-person fire clip: the engine only animates player bodies.
		if ( Holder is Sandbox.Npcs.BaseNpc npc ) npc.Animation?.Trigger( "attack" );
		if ( secondary ) SetNextFire( mode.FireRate );
		else SetNextPrimaryFire( mode.FireRate );
		TimeSinceShoot = 0;

		switch ( mode.Kind )
		{
			case FireKind.Hitscan:
			case FireKind.Pellets:
				ShootVolley( mode, secondary );
				break;
			case FireKind.Projectile:
			case FireKind.Flame:
			case FireKind.Throw:
				{
					// Dual flare revolvers alternate hands like the other dual pistols, and fire from that gun.
					bool left = !secondary && WeaponModel is KfWeaponModel { IsDual: true } && _nextShotLeft;
					if ( !secondary && WeaponModel is KfWeaponModel { IsDual: true } ) _nextShotLeft = !_nextShotLeft;
					void LaunchAll() { for ( int i = 0; i < Math.Max( mode.Pellets, 1 ); i++ ) Launch( mode, left, charge ); }
					if ( mode.HitDelay > 0 ) _ = Delayed( mode.HitDelay, LaunchAll );
					else LaunchAll();
					// Held fire loops its clip and sound from IsStreaming instead of restarting them every shot.
					if ( !mode.Continuous ) PlayAction( secondary, mode.Sound, left, flash: mode.Kind == FireKind.Projectile && mode.MuzzleFlash );
					break;
				}
			case FireKind.Melee when mode.Continuous:
				// The chainsaw cuts every FireRate while held, with no wind-up.
				Swing( mode );
				break;
			case FireKind.Melee:
				PlayAction( secondary, mode.Sound );
				_ = Delayed( mode.HitDelay, () => Swing( mode ) );
				break;
			case FireKind.Heal:
				var patient = secondary ? Attacker : FindPatient( mode.Range );
				if ( patient is null ) return;
				PlayAction( secondary, mode.Sound );
				_ = Delayed( mode.HitDelay, () => Heal( patient, HealAmount ) );
				break;
			case FireKind.Weld:
				PlayAction( secondary, mode.Sound );
				break;
		}
	}

	void ShootVolley( KfFireMode mode, bool secondary )
	{
		float damage = Game.Random.Float( mode.DamageMin, Math.Max( mode.DamageMin, mode.DamageMax ) );
		var spread = new Vector2( mode.SpreadDegrees, mode.SpreadDegrees ) * SpreadScale;
		var pellets = ShootBullets( Math.Max( mode.Pellets, 1 ), spread, mode.Range, 1, damage, damage * 50 );
		if ( mode.Burns )
			foreach ( var tr in pellets )
				if ( tr.GameObject?.GetComponentInParent<KfZed>() is { } zed ) IgniteZed( zed.GameObject, damage, Attacker );
		if ( secondary ) { PlayAction( true, mode.Sound, flash: mode.MuzzleFlash ); return; }
		var volley = new ShotEffect[pellets.Length];
		for ( int i = 0; i < pellets.Length; i++ )
		{
			var tr = pellets[i];
			volley[i] = new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, NoEvents: i > 0 );
		}
		ShootEffects( volley );
	}

	/// <summary>
	/// Ammo a charged shot uses, as <c>HuskGunFire.ModeDoFire</c>: 1 plus one per ninth of a full charge, 10 when full,
	/// and no more than is left.
	/// </summary>
	int ChargeCost( KfFireMode mode, float held )
	{
		int cost = held >= mode.MaxChargeTime ? 10 : (int)(1 + held / (mode.MaxChargeTime / 9));
		if ( UsesAmmo && !UsesClips && PrimaryAmmoType is not null ) cost = Math.Min( cost, Math.Max( GetReserveAmmo( PrimaryAmmoType ), 1 ) );
		return cost;
	}

	/// <summary>The projectile a charged shot fires, as <c>HuskGunFire.GetDesiredProjectileClass</c>.</summary>
	static GameObject ChargedProjectile( KfFireMode mode, float held )
	{
		if ( held < mode.MaxChargeTime * 0.33f ) return mode.WeakProjectile ?? mode.Projectile;
		if ( held < mode.MaxChargeTime * 0.66f ) return mode.Projectile;
		return mode.StrongProjectile ?? mode.Projectile;
	}

	/// <summary>
	/// Where projectiles leave from. A player in first person sees the shot leave the view model's muzzle (the
	/// <paramref name="left"/> gun's on dual pistols): <see cref="PlaceViewModel"/> stretches that model so it covers
	/// the same part of the screen at the camera's field of view, so its muzzle's world position is where the barrel
	/// appears on screen. Everyone else (third person, NPCs) shoots from the third-person gun's muzzle in the holder's
	/// hand. Null when there's neither.
	/// </summary>
	Vector3? Muzzle( bool left )
	{
		if ( !IsProxy && Holder is PlayerController { ThirdPerson: false } && ViewModel.IsValid() && ViewModel.Active
			&& ViewModel.GetComponentInChildren<KfWeaponModel>( true ) is { } view
			&& (view.IsDual && left ? view.LeftMuzzle : view.RightMuzzle) is { } shown && shown.IsValid() )
			return Placed( shown );
		if ( WorldModel.IsValid() && WorldModel.GetComponentInChildren<KfWeaponModel>( true )?.RightMuzzle is { } held && held.IsValid() )
			return Placed( held );
		if ( WeaponModel is not KfWeaponModel model ) return null;
		var muzzle = model.IsDual && left ? model.LeftMuzzle : model.RightMuzzle;
		return muzzle.IsValid() ? Placed( muzzle ) : null;

		// Sockets follow their bone just before rendering, which a dedicated server never does.
		static Vector3 Placed( GameObject socket )
		{
			socket.GetComponent<KfBoneSocket>()?.Place();
			return socket.WorldPosition;
		}
	}

	void Launch( KfFireMode mode, bool left, float charge = -1 )
	{
		var prefab = charge >= 0 ? ChargedProjectile( mode, charge ) : mode.Projectile;
		if ( prefab is null ) return;
		var aim = AimRay;
		var start = aim.Position + aim.Forward * 16;
		var forward = aim.Forward;
		// Leave from the shown gun's muzzle (the fired hand's on dual pistols), aimed at what the crosshair is on. When
		// something stands between the eye and the muzzle (the barrel through a wall), keep the eye's start, so the
		// shot can't begin on the far side.
		if ( Muzzle( left ) is { } muzzle && !BulletTrace( new Ray( aim.Position, (muzzle - aim.Position).Normal ), aim.Position.Distance( muzzle ), 1 ).Run().Hit )
		{
			var target = BulletTrace( aim, 4096, 1 ).Run().EndPosition;
			start = muzzle;
			forward = (target - start).Normal;
		}
		var spread = mode.SpreadDegrees;
		var direction = Rotation.LookAt( forward ) * Rotation.From( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), 0 );
		var shot = prefab.Clone( new CloneConfig { StartEnabled = false, Transform = new Transform( start, direction ) } );
		// The shot is still disabled here, so include disabled components or the projectile is never aimed.
		if ( shot.GetComponent<KfProjectile>( true ) is { } projectile )
		{
			projectile.Attacker = Attacker;
			projectile.Weapon = GameObject;
			projectile.Velocity = direction.Forward * projectile.Speed;
			if ( charge >= 0 )
			{
				// HuskGunFire.PostSpawnProjectile: up to double damage and triple radius at full charge, and impact damage
				// scaled by the hold.
				float fraction = charge / mode.MaxChargeTime;
				projectile.ImpactDamage *= charge * 2.5f;
				projectile.Damage *= 1 + fraction;
				projectile.DamageRadius *= 1 + fraction * 2;
			}
		}
		shot.Enabled = true;
		shot.NetworkSpawn();
	}

	/// <summary>
	/// Where a swing reaches from. An NPC's aim ray starts at its feet when the weapon has no muzzle, so its
	/// melee trace hit the floor at once; it swings from its eyes instead.
	/// </summary>
	Ray MeleeRay
	{
		get
		{
			if ( Holder is not Sandbox.Npcs.BaseCombatNpc npc ) return AimRay;
			// Its aim is level and points at the target: swing along it from eye height, angled down to the chest.
			return new Ray( npc.EyePosition, (AimRay.Forward.WithZ( 0 ).Normal - Vector3.Up * 0.3f).Normal );
		}
	}

	void Swing( KfFireMode mode )
	{
		if ( !IsValid ) return;
		var tr = BulletTrace( MeleeRay, mode.Range, 6 ).Run();
		if ( !tr.Hit ) return;
		float damage = Game.Random.Float( mode.DamageMin, Math.Max( mode.DamageMin, mode.DamageMax ) ) + MathF.Floor( Game.Random.Float( 0, mode.ExtraDamage ) );
		ShootBullet( tr, damage, mode.DamageMin * 20, ["melee"] );
		ImpactEffect( tr );
	}

	[Rpc.Host]
	static void IgniteZed( GameObject zed, float damage, GameObject attacker )
	{
		if ( zed.IsValid() && zed.GetComponent<KfZed>() is { } target ) target.Ignite( damage, attacker );
	}

	GameObject FindPatient( float range )
	{
		var tr = BulletTrace( AimRay, range, 8 ).Run();
		return tr.GameObject?.GetComponentInParent<Component.IDamageable>() is Component { } target && target.GameObject != Attacker ? target.GameObject : null;
	}

	/// <summary>Restores health on anything damageable (players and NPCs), capped at its maximum.</summary>
	[Rpc.Host]
	static void Heal( GameObject patient, float amount )
	{
		if ( !patient.IsValid() || patient.GetComponentInParent<Component.IDamageable>() is not { } target ) return;
		if ( target.Health <= 0 ) return;
		target.Health = Math.Min( target.Health + amount, target.MaxHealth > 0 ? target.MaxHealth : 100 );
	}

	async Task Delayed( float seconds, Action action )
	{
		if ( seconds > 0 ) await Task.DelaySeconds( seconds );
		if ( IsValid ) action();
	}

	/// <summary>Dual pistols fire from alternate hands, as in KF: point the muzzle at this shot's gun first.</summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( !shot.NoEvents && WeaponModel is KfWeaponModel { IsDual: true } model )
		{
			model.SetSide( _nextShotLeft );
			_nextShotLeft = !_nextShotLeft;
		}
		base.OnShootEffects( shot );
	}

	/// <summary>
	/// Animation and sound for modes without bullet effects (and every alternate mode). <paramref name="left"/> picks
	/// the hand of a dual weapon; <paramref name="flash"/> shows the engine's muzzle flash, as bullets do.
	/// </summary>
	[Rpc.Broadcast]
	void PlayAction( bool secondary, SoundEvent sound, bool left = false, bool flash = false )
	{
		if ( sound is not null && !Application.IsDedicatedServer ) GameObject.PlaySound( sound );
		if ( WeaponModel is KfWeaponModel { IsDual: true } model && !secondary ) model.SetSide( left );
		if ( flash && !Application.IsDedicatedServer ) WeaponModel?.DoMuzzleEffect();
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( secondary ? "b_attack2" : "b_attack" );
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( IronSightFov > 0 && _aimBlend > 0 ) view.FieldOfView = view.FieldOfView.LerpTo( MathF.Min( IronSightFov, view.FieldOfView ), _aimBlend );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, in view );
		if ( !ViewModel.IsValid() ) return;
		// KF draws weapons with their own horizontal FOV. Squash the model so it covers the same part of the screen.
		var rect = camera.ScreenRect;
		float aspect = rect.Height > 0 ? rect.Width / rect.Height : Screen.Aspect;
		float tangent = MathF.Tan( (view.FieldOfView * 0.5f).DegreeToRadian() );
		if ( camera.FovAxis == CameraComponent.Axis.Vertical ) tangent *= aspect;
		// KF narrows the weapon's FOV while aiming so the sights line up with the screen centre.
		float displayFov = ZoomedDisplayFov > 0 ? DisplayFov.LerpTo( ZoomedDisplayFov, _aimBlend ) : DisplayFov;
		float stretch = tangent / MathF.Tan( (displayFov * 0.5f).DegreeToRadian() );
		var scale = new Vector3( 1, stretch, stretch );
		ViewModel.WorldScale = scale;
		// KF's iron sights (BaseKFWeapon.ZoomIn, done natively): the gun slides from its hip offset to none, which puts
		// its sights on the eye, while its FOV narrows to ZoomedDisplayFOV. Pawn.CalcDrawOffset scales the offset by
		// 90 / DisplayFOV.
		var offset = ViewOffset * (1 - _aimBlend) * (90f / displayFov);
		ViewModel.WorldPosition += view.Rotation * (offset * scale);
		float tilt = MathF.Sin( _aimBlend * MathF.PI );
		if ( tilt > 0.001f ) ViewModel.WorldRotation = view.Rotation * (ZoomInRotation * tilt).ToRotation();
	}
}
