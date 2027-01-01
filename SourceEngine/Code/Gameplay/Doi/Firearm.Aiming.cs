using System;

namespace Source1.Doi;

/// <summary>
/// Aiming down the sights, held on secondary attack as Sandbox's own guns are. Day of Infamy authors it as a pose layered over
/// whatever the viewmodel plays, which carries the gun to the eye, with calmer shots of its own and a narrower view. Its free aim
/// and sway are left out, and the gun is held steady.
/// </summary>
public partial class Firearm : PlayerController.IEvents
{
	const string AimIdle = "ACT_VM_IIDLE", AimIdleEmpty = "ACT_VM_IIDLE_EMPTY", AimShot = "ACT_VM_ISHOOT",
		AimLastShot = "ACT_VM_ISHOOT_LAST", AimCycleStart = "ACT_VM_ISHOOT_START", AimCycleEnd = "ACT_VM_ISHOOT_END",
		AimSelector = "ACT_VM_IFIREMODE";

	static readonly string[] AimActivities = [AimIdle, AimIdleEmpty, AimShot, AimLastShot, AimCycleStart, AimCycleEnd, AimSelector];

	bool _aimShown;
	float _aim;
	float _lookScale = 1;

	// Sandbox's guns aim into a fifth of their cone; the theaters give no figure of their own. Their "recoil_ironsight_frac" is 0.6 at
	// the base. Some entries raise it to 1 or more, on top of per-weapon recoil that is not used here, so the base holds for every gun.
	const float AimedSpread = 0.2f, AimedRecoil = 0.6f;

	/// <summary>Whether the holder is aiming. Synced, so the host traces the shot with the aimed cone too.</summary>
	[Sync] public bool IsAiming { get; set; }

	AimData Sights => (Setup.Data as WeaponData)?.Aim;

	/// <summary>The share of its cone an aimed shot keeps. A shotgun's pattern comes from its shell and stays as wide.</summary>
	float SpreadShare => IsAiming && Ballistics.Pellets <= 1 ? AimedSpread : 1;

	protected override bool KickView( Angles? punchOverride = null )
	{
		if ( !IsAiming ) return base.KickView( punchOverride );
		var (pitch, yaw, punchPitch, punchYaw, punchRoll) = (RecoilPitch, RecoilYaw, PunchPitch, PunchYaw, PunchRoll);
		(RecoilPitch, RecoilYaw, PunchPitch, PunchYaw, PunchRoll) =
			(pitch * AimedRecoil, yaw * AimedRecoil, punchPitch * AimedRecoil, punchYaw * AimedRecoil, punchRoll * AimedRecoil);
		try
		{
			return base.KickView( punchOverride is { } punch ? punch * AimedRecoil : null );
		}
		finally
		{
			(RecoilPitch, RecoilYaw, PunchPitch, PunchYaw, PunchRoll) = (pitch, yaw, punchPitch, punchYaw, punchRoll);
		}
	}

	/// <summary>How far to the sights the gun is, 0 to 1, eased at both ends.</summary>
	float Aimed => _aim * _aim * (3 - 2 * _aim);

	protected override void Think()
	{
		base.Think();
		IsAiming = Sights is not null && HasOwner && !IsReloading && !IsDeploying && Input.Down( "attack2" );
		ThinkSelector();
		ThinkSprint();
	}

	/// <summary>Every weapon has a sprint clip that carries the gun low while its holder runs. Shooting, aiming or reloading brings it back up.</summary>
	void ThinkSprint()
	{
		if ( WeaponModel is not ViewModel view ) return;
		var player = Owner;
		var running = player.IsValid() && player.RunByDefault != Input.Down( player.AltMoveButton );
		var sprinting = running && player.Velocity.WithZ( 0 ).Length > 40 && player.IsOnGround && !player.IsDucking && Input.AnalogMove.x > 0;
		view.Sprinting = sprinting && !IsAiming && !IsReloading && TimeSinceShoot > 0.5f;
	}

	internal override string AimPoseClip( Model model )
	{
		Setup.Data ??= WeaponSetup.ReadData( this );
		return Sights?.Pose is { } pose && model.AnimationClips().ContainsKey( pose ) ? pose : null;
	}

	/// <summary>Every aimed clip the viewmodel has, so it can play any of them.</summary>
	IEnumerable<(string Name, bool Loop)> AimSequences => ViewModelMesh is not { IsValid: true } model ? []
		: ModelSequences.Of( model ).All.Where( x => !x.Delta && AimActivities.Contains( x.Activity ) && model.AnimationClips().ContainsKey( x.Name ) )
			.Select( x => (x.Name, x.Looping) );

	/// <summary>The idle of an aimed or unaimed gun. Not every weapon has an aimed one; its pose alone aims the usual idle.</summary>
	string IdleFor( bool aimed )
	{
		var empty = UsesPrimaryClip && Clip1 == 0;
		if ( aimed && ViewSequence( empty ? AimIdleEmpty : AimIdle ) is { } sighted ) return sighted;
		return (empty ? ViewSequence( "ACT_VM_IDLE_EMPTY" ) : null) ?? ViewSequence( "ACT_VM_IDLE" );
	}

	internal override string SelectIdleClip( WeaponClips clips ) => IsAiming ? IdleFor( true ) : null;

	/// <summary>The aimed clip for a shot, or null where the weapon has none and the usual one serves.</summary>
	string AimedShot() => !IsAiming ? null
		: (UsesPrimaryClip && Clip1 == 0 ? ViewSequence( AimLastShot ) : null) ?? ViewSequence( AimCycleStart ) ?? ViewSequence( AimShot );

	internal override string SelectPumpClip() => IsAiming ? ViewSequence( AimCycleEnd ) : null;

	// Some aiming poses, the Lee-Enfield's and Springfield's among them, turn the arms to put the hands on a resting gun. Laid over a
	// hand that has left it to work the bolt or the selector, they carry that hand astray. Meanwhile the whole viewmodel is moved to
	// the sights instead, as far as the pose moves the gun, which leaves the hands where the animation has them.
	const float HandOver = 0.15f;
	Model _posed;
	Vector3 _rigidAim;
	float _working;

	/// <summary>Carries the viewmodel to and from the sights.</summary>
	void PlaceAim( ViewModel model )
	{
		if ( _posed != model.Renderer.Model )
		{
			_posed = model.Renderer.Model;
			_rigidAim = RigidAim( _posed );
		}
		var busy = _rigidAim != Vector3.Zero && model.PlayingClip is { } playing
			&& (playing == ViewSequence( AimCycleEnd ) || playing == ViewSequence( AimSelector ));
		_working = Math.Clamp( _working + (busy ? Time.Delta : -Time.Delta) / HandOver, 0, 1 );
		model.AimBlend = Aimed * (1 - _working);
		if ( _aimShown == IsAiming ) return;
		_aimShown = IsAiming;
		// A shot or draw in progress finishes first; only a resting gun changes its idle at once.
		if ( model.PlayingClip == IdleFor( !IsAiming ) ) model.PlaySequence( IdleFor( IsAiming ) );
	}

	/// <summary>How far an aiming pose moves the gun, for a pose that also turns the arms. Zero for one that moves them all together.</summary>
	Vector3 RigidAim( Model model )
	{
		if ( Sights?.Pose is not { } pose || ContentMount?.BuiltAnimations( model.ResourcePath ) is not { } animations
			|| !animations.Clips.TryGetValue( pose, out var clip ) || clip.ReadFrames().Frames is not [var frame, ..] ) return Vector3.Zero;
		var bones = animations.Bones.Take( frame.Length ).Select( ( bone, i ) => (bone.Name, bone.Parent, Change: frame[i]) ).ToArray();
		if ( !bones.Any( x => x.Name.EndsWith( " Hand" ) && x.Change.Rotation.Distance( Rotation.Identity ) > 5 ) ) return Vector3.Zero;
		// The gun is the skeleton's other root, the one the pose moves.
		return bones.Where( x => x.Parent is null ).Select( x => x.Change.Position ).OrderByDescending( x => x.Length ).FirstOrDefault();
	}

	internal override Vector3 ViewOffset( Vector3 offset ) => offset + _rigidAim * (Aimed * _working);

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		_lookScale = 1;
		if ( Sights is not { } sights || !HasOwner || Owner.ThirdPerson ) _aim = 0;
		else _aim = Math.Clamp( _aim + Time.Delta / (IsAiming ? MathF.Max( sights.InTime, 0.01f ) : -MathF.Max( sights.OutTime, 0.01f )), 0, 1 );

		if ( _aim > 0 )
		{
			// The theater narrows Day of Infamy's own view of 90 degrees; the same magnification is kept from the player's.
			var unaimed = view.FieldOfView;
			view.FieldOfView = MathX.Lerp( unaimed, ZoomedFov( unaimed, 90 + Sights.FovOffset ), Aimed );
			_lookScale = view.FieldOfView / unaimed;
		}
		base.ModifyCamera( camera, ref view );
	}

	// The mouse turns the view less the closer it looks.
	void PlayerController.IEvents.OnEyeAngles( ref Angles angles )
	{
		if ( IsActive ) angles *= _lookScale;
	}

	// The viewmodel has its own lens, which the theater also sets for aiming.
	internal override float ViewModelFovOffset =>
		Sights?.ViewModelFov is { } aimed && Setup.Data?.ViewModelFov is { } hip ? (hip - aimed) * Aimed : 0;

	// Held to the eye the gun neither bobs nor trails the view, or its sights would wander off the shot.
	internal override float ViewModelSway => 1 - Aimed;

	internal override ViewModelMotion.Settings MotionSettings => _aim <= 0 ? base.MotionSettings : base.MotionSettings with
	{
		ForwardBob = base.MotionSettings.ForwardBob * (1 - Aimed),
		SideBob = base.MotionSettings.SideBob * (1 - Aimed),
		UpBob = base.MotionSettings.UpBob * (1 - Aimed),
		BobAngles = base.MotionSettings.BobAngles * (1 - Aimed)
	};

	// The sights stand in for the crosshair.
	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( Aimed < 0.5f ) base.DrawCrosshair( painter, center );
	}

	// Holding the sights up must not keep a viewmodel from returning to its idle after a shot.
	internal override bool ShouldPlayIdle => !UsesPrimaryClip || IncrementalReloading || !(Input.Down( "attack1" ) || Input.Down( "reload" ));

	protected override void OnHolstered()
	{
		IsAiming = _aimShown = false;
		_working = 0;
		_aim = 0;
		_lookScale = 1;
		base.OnHolstered();
	}
}
