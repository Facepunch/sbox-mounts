using System;

namespace Source1.R2;

public sealed partial class Firearm
{
	Vector3 _kickOffset, _kickVelocity;
	float _kickValue;
	TimeSince _sinceKickValue;

	/// <summary>
	/// A shot's view kick: the base and random angles (yaw's random outside its inner exclusion, roll's either way) scaled by
	/// the sustained-fire scale, which goes from min to max as a per-shot value builds and decays, with its own scale for the
	/// first shot. The hard part moves the kick spring at once, the soft part sets it moving; the permanent part turns the aim.
	/// </summary>
	void KickView( WeaponScriptData script )
	{
		if ( script.Kick is not { } kick || !LocalPlayer ) return;
		var ads = Aim;
		var value = Math.Max( 0, _kickValue - Math.Max( 0, _sinceKickValue - kick.ValueDecayDelay ) * kick.ValueDecayRate );
		var range = Vector2.Lerp( kick.HipScale, kick.AdsScale, ads );
		var t = kick.ValueLerpEnd > kick.ValueLerpStart ? Math.Clamp( (value - kick.ValueLerpStart) / (kick.ValueLerpEnd - kick.ValueLerpStart), 0, 1 ) : 1;
		var scale = MathX.Lerp( range.x, range.y, t );
		if ( value <= 0 && (ads >= 0.5f ? kick.AdsFirstShot : kick.HipFirstShot) is { } first ) scale = first;
		_kickValue = value + kick.ValuePerShot;
		_sinceKickValue = 0;

		var (crouched, air, moving, _) = Stance();
		if ( crouched ) scale *= kick.DuckScale;
		if ( air ) scale *= MathX.Lerp( 1, kick.AirScaleAds, ads );
		if ( moving ) scale *= kick.MoveScale;

		var angles = new Vector3(
			kick.Base.x + Random.Shared.Float( -1, 1 ) * kick.Random.x,
			kick.Base.y + Outside( kick.Random.y, kick.YawInner ),
			kick.Base.z + Random.Shared.Float( kick.Roll.x, kick.Roll.y ) * (Random.Shared.Next( 2 ) * 2 - 1) ) * scale;
		var (stiffness, _) = Spring( kick );
		_kickOffset += angles * kick.Hard;
		_kickVelocity += angles * kick.Soft * new Vector3( MathF.Sqrt( stiffness.x ), MathF.Sqrt( stiffness.y ), MathF.Sqrt( stiffness.z ) );

		var perm = new Angles( kick.PermBase.x + Outside( kick.PermRandom.x, kick.PermInner.x ), kick.PermBase.y + Outside( kick.PermRandom.y, kick.PermInner.y ), 0 ) * scale;
		if ( perm != Angles.Zero ) Owner.EyeAngles += perm;

		static float Outside( float random, float inner )
		{
			var magnitude = MathF.Abs( random );
			if ( magnitude <= 0 ) return 0;
			var low = Math.Min( MathF.Abs( inner ), magnitude );
			return Random.Shared.Float( low, magnitude ) * (Random.Shared.Next( 2 ) * 2 - 1);
		}
	}

	/// <summary>The kick spring's stiffness and damping per axis (pitch, yaw, roll), from the hip to aimed (scripts/weapons/springs.txt).</summary>
	(Vector3 Stiffness, Vector3 Damping) Spring( WeaponScriptData.ViewKick kick )
	{
		var spring = ViewKickSprings.Get( ContentMount, kick.Spring );
		var ads = Aim;
		return (Vector3.Lerp( spring.HipStiffness, spring.AdsStiffness, ads ), Vector3.Lerp( spring.HipDamping, spring.AdsDamping, ads ));
	}

	/// <summary>
	/// x'' = -k x - d x' per axis, in steps short enough for the stiff roll springs. A frame hitch is taken as a short frame,
	/// which the steps stay stable over.
	/// </summary>
	void UpdateKick( WeaponScriptData script, float delta )
	{
		if ( script.Kick is not { } kick || (_kickOffset.IsNearlyZero( 0.0001f ) && _kickVelocity.IsNearlyZero( 0.0001f ))
			|| !float.IsFinite( _kickOffset.x + _kickOffset.y + _kickOffset.z + _kickVelocity.x + _kickVelocity.y + _kickVelocity.z ) )
		{
			_kickOffset = _kickVelocity = default;
			return;
		}
		delta = Math.Min( delta, 0.05f );
		var (k, d) = Spring( kick );
		var steps = (int)Math.Clamp( MathF.Ceiling( delta * MathF.Sqrt( Math.Max( k.x, Math.Max( k.y, k.z ) ) ) / 0.1f ), 1, 64 );
		var h = delta / steps;
		for ( var i = 0; i < steps; i++ )
		{
			_kickVelocity += (-k * _kickOffset - d * _kickVelocity) * h;
			_kickOffset += _kickVelocity * h;
		}
	}

	/// <summary>The weapon's share of the kick and its scale on the viewmodel, from the hip to aimed.</summary>
	Vector2 WeaponShare => Script?.Kick is { } kick ? Vector2.Lerp( kick.HipWeapon, kick.AdsWeapon, Aim ) : Vector2.Zero;

	/// <summary>The camera's share of the weapon punch, and the whole base punch (jumps and landings, see Firearm.Punch).</summary>
	Angles CameraKick => LocalPlayer
		? new Angles( _kickOffset.x, _kickOffset.y, _kickOffset.z ) * (1 - WeaponShare.x) + BasePunch + (Script?.ZoomAngleShift ?? Angles.Zero) * Aim
		: Angles.Zero;

	internal override Rotation ViewModelKick
	{
		get
		{
			if ( !LocalPlayer ) return Rotation.Identity;
			var share = WeaponShare;
			return Rotation.From( new Angles( _kickOffset.x, _kickOffset.y, _kickOffset.z ) * (share.x * share.y) );
		}
	}

	/// <summary>The kick turns the view, and the shots go where it looks.</summary>
	public override Ray AimRay
	{
		get
		{
			var ray = base.AimRay;
			var kick = CameraKick;
			return kick == Angles.Zero ? ray : ray with { Forward = (Rotation.LookAt( ray.Forward ) * Rotation.From( kick )).Forward };
		}
	}

	// The pilot's sprint camera (scripts/players/mp/pilot_base.set, which the campaign's pilot_solo.set keeps): the eye drops by
	// sprintViewOffset once the sprint has gone on for sprintStartDelay, easing in over sprintStartDuration and out over
	// sprintEndDuration. Titanfall has no sprint FOV change; only sliding scales it (slideFOVScale).
	const float SprintViewOffset = -6, SprintStartDelay = 0.2f, SprintStartDuration = 0.8f, SprintEndDuration = 0.15f;
	float _sprintView;
	TimeSince _sprintStarted;
	bool _sprintViewOn;

	void UpdateSprintView( bool sprinting )
	{
		if ( sprinting && !_sprintViewOn ) _sprintStarted = 0;
		_sprintViewOn = sprinting;
		_sprintView = sprinting
			? (_sprintStarted < SprintStartDelay ? _sprintView : Math.Min( 1, _sprintView + Time.Delta / SprintStartDuration ))
			: Math.Max( 0, _sprintView - Time.Delta / SprintEndDuration );
	}

	DepthOfField _weaponDepth;

	void ReleaseWeaponDepth()
	{
		if ( _weaponDepth.IsValid() ) _weaponDepth.Destroy();
		_weaponDepth = null;
	}

	void UpdateWeaponDepth( CameraComponent camera )
	{
		if ( PuttingAway || !LocalPlayer || !IsActive || !camera.EnablePostProcessing || Owner.ThirdPerson || Script is not { } script )
		{
			ReleaseWeaponDepth();
			return;
		}

		var depth = Vector2.Lerp( script.HipNearDepth, script.AdsNearDepth, Aim );
		if ( depth.y <= depth.x || depth.y <= 0 )
		{
			ReleaseWeaponDepth();
			return;
		}

		if ( _weaponDepth.IsValid() && _weaponDepth.GameObject != camera.GameObject ) ReleaseWeaponDepth();
		if ( !_weaponDepth.IsValid() )
		{
			// Leave a scene-authored camera effect untouched.
			if ( camera.GameObject.GetComponent<DepthOfField>( true ).IsValid() ) return;
			_weaponDepth = camera.GameObject.AddComponent<DepthOfField>();
			_weaponDepth.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
			_weaponDepth.FrontBlur = true;
			_weaponDepth.BackBlur = false;
		}
		_weaponDepth.FocalDistance = depth.y;
		_weaponDepth.FocusRange = depth.y - depth.x;
	}

	float LensZoom( WeaponScriptData script )
	{
		var span = script.ZoomFovEnd - script.ZoomFovStart;
		var t = span > 0 ? Math.Clamp( (_zoom - script.ZoomFovStart) / span, 0, 1 ) : 1;
		return t * t * (3 - 2 * t);
	}

	internal override float ViewModelFovOffset
	{
		get
		{
			if ( _zoom <= 0 || Script is not { ZoomFov: > 0 } script || WeaponModel is not ViewModel model ) return 0;
			if ( !script.BodyGroups.TryGetValue( "sight_aog", out var choice ) || choice == 0 ) return 0;

			// The AOG lens is part of the weapon mesh, projected separately from the world.
			return (model.FieldOfView - script.ZoomFov) * LensZoom( script );
		}
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var kick = CameraKick;
		if ( kick != Angles.Zero ) view.Rotation *= Rotation.From( kick );
		if ( LocalPlayer && _sprintView > 0 && ActiveParkour is null ) view.Position += Vector3.Up * (SprintViewOffset * _sprintView * _sprintView * (3 - 2 * _sprintView));
		base.ModifyCamera( camera, ref view );
		UpdateWeaponDepth( camera );
		_lookScale = 1;
		if ( Script is not { ZoomFov: > 0 } script || _zoom <= 0 ) return;

		// The lens narrows over its part of the aim-in, by zoom_fov's magnification of Titanfall's 70 degrees.
		var t = LensZoom( script );
		var magnification = MathF.Tan( (DefaultFov * 0.5f).DegreeToRadian() ) / MathF.Tan( (script.ZoomFov * 0.5f).DegreeToRadian() );
		var unzoomed = view.FieldOfView;
		var zoomed = (2 * MathF.Atan( MathF.Tan( (unzoomed * 0.5f).DegreeToRadian() ) / magnification )).RadianToDegree();
		view.FieldOfView = MathX.Lerp( unzoomed, zoomed, t );
		_lookScale = view.FieldOfView / unzoomed;
	}

	ViewModel _scopedOn;
	WeaponScriptData _viewGroupsFor;
	ViewModel _viewGroupsOn;
	Model _viewGroupsModel;
	bool _viewGroupsScoped;
	string _appliedScopePart;
	readonly HashSet<string> _appliedBodyGroups = new( StringComparer.OrdinalIgnoreCase );

	internal bool IsFullscreenScoped => _scopedOn is not null && _scopedOn == WeaponModel;

	internal float ScopeOpacity
	{
		get
		{
			if ( !LocalPlayer || !IsActive || Script is not { } script ) return 0f;
			if ( !HasFullscreenScope( script ) ) return 0f;
			var start = float.IsFinite( script.ZoomScopeStart ) ? Math.Clamp( script.ZoomScopeStart, 0f, 0.99f ) : 0.2f;
			var end = float.IsFinite( script.ZoomScopeEnd ) ? Math.Clamp( script.ZoomScopeEnd, start + 0.01f, 1f ) : 0.7f;
			return Math.Clamp( (_zoom - start) / (end - start), 0f, 1f );
		}
	}

	static bool HasFullscreenScope( WeaponScriptData script ) => script is { AdsScope: { Length: > 0 }, AdsScopeSet: > 0 }
		|| !string.IsNullOrEmpty( script?.ScopeReticle );

	void OnViewGroupsInvalidated()
	{
		_viewGroupsFor = null;
		_viewGroupsOn = null;
		_viewGroupsModel = null;
	}

	/// <summary>
	/// The fullscreen scope is part of the sniper viewmodel: scoped, it shows its ads_scopes choice (the black housing, ranging
	/// ruler and reticle drawn at the eye) and hides the gun's MAINBODY, which client.dll looks up on every viewmodel, and the
	/// optics its script shows. The script's body groups (attachments included) are applied whenever the effective script changes.
	/// </summary>
	void UpdateScope( ViewModel view, WeaponScriptData script, bool scoped )
	{
		if ( view is null || script is null || view.Renderer is not { Model: { } model } renderer ) return;
		if ( _viewGroupsOn == view && _viewGroupsModel == model && _viewGroupsFor == script && _viewGroupsScoped == scoped ) return;
		if ( _viewGroupsOn != view || _viewGroupsModel != model )
		{
			_appliedScopePart = null;
			_appliedBodyGroups.Clear();
		}
		_viewGroupsOn = view;
		_viewGroupsModel = model;
		_viewGroupsFor = script;
		_viewGroupsScoped = scoped;
		var hasScope = script is { AdsScope: { Length: > 0 } part, AdsScopeSet: > 0 } && model.Parts.Get( part ) is not null;
		_scopedOn = hasScope && scoped ? view : null;
		var arms = view.GameObject.Children.FirstOrDefault( child => child.Name == Weapons.ArmsObjectName );
		if ( arms?.GetComponent<SkinnedModelRenderer>() is { } armsRenderer )
			armsRenderer.RenderOptions.Overlay = _scopedOn is null;

		if ( _appliedScopePart is not null && (!hasScope || !string.Equals( _appliedScopePart, script.AdsScope, StringComparison.OrdinalIgnoreCase )) )
		{
			if ( model.Parts.Get( _appliedScopePart ) is not null ) renderer.SetBodyGroup( _appliedScopePart, 0 );
			if ( model.Parts.Get( "MAINBODY" ) is not null ) renderer.SetBodyGroup( "MAINBODY", 0 );
			_appliedScopePart = null;
		}
		foreach ( var group in _appliedBodyGroups )
			if ( !script.BodyGroups.ContainsKey( group ) && model.Parts.Get( group ) is not null )
				renderer.SetBodyGroup( group, 0 );
		_appliedBodyGroups.Clear();
		if ( hasScope )
		{
			_appliedScopePart = script.AdsScope;
			renderer.SetBodyGroup( script.AdsScope, scoped ? script.AdsScopeSet : 0 );
			if ( model.Parts.Get( "MAINBODY" ) is not null ) renderer.SetBodyGroup( "MAINBODY", scoped ? 1 : 0 );
		}
		foreach ( var (group, choice) in script.BodyGroups )
		{
			if ( model.Parts.Get( group ) is null ) continue;
			renderer.SetBodyGroup( group, hasScope && scoped ? 0 : choice );
			_appliedBodyGroups.Add( group );
		}
	}

	bool IsScoped( WeaponScriptData script )
	{
		if ( !HasFullscreenScope( script ) ) return false;
		var end = float.IsFinite( script.ZoomScopeEnd ) ? Math.Clamp( script.ZoomScopeEnd, 0.01f, 1f ) : 0.7f;
		return _zoom >= end;
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles angles )
	{
		if ( _lookScale < 1 ) angles *= _lookScale;
	}

	/// <summary>The script's RUI crosshair as the game draws it, given the arguments client.dll feeds it (see <see cref="RuiCrosshair"/>).</summary>
	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( Scene.Camera is not { } camera || !Owner.IsValid() )
		{
			if ( !IsFullscreenScoped ) base.DrawCrosshair( painter, center );
			return;
		}
		DrawThreatScope( painter, camera );
		if ( IsFullscreenScoped ) return;
		if ( Script is not { Crosshair: { } ui } script )
		{
			base.DrawCrosshair( painter, center );
			return;
		}
		var (_, _, _, sprinting) = Stance();
		var fadeForSprint = sprinting && !script.CrosshairForceSprintFadeDisabled;
		var firing = script.CrosshairTracksFiring && Firing;
		var redRange = script.RedCrosshairRange > 0 ? script.RedCrosshairRange : 2000f;
		var team = RuiCrosshair.TeamColor( Scene, new Ray( camera.WorldPosition, camera.WorldRotation.Forward ), Owner.GameObject, redRange );
		var spread = RuiCrosshair.AdjustedSpread( CurrentSpread.x + script.CrosshairSpread, camera );
		RuiCrosshair.Draw( painter, center, ui, new( spread, Aim, fadeForSprint, IsReloading, firing, team, SmartLocked, ChargeFraction, ArcherLocked, ArcherLockProgress, script.IsAmped ) );
		DrawSmartAmmo( painter, camera );
	}
}

/// <summary>Titanfall's view kick springs, read once from scripts/weapons/springs.txt.</summary>
static class ViewKickSprings
{
	public readonly record struct Spring( Vector3 HipStiffness, Vector3 HipDamping, Vector3 AdsStiffness, Vector3 AdsDamping );

	static Dictionary<string, Spring> _springs;
	/// <summary>For a spring the file lacks: the R-201's.</summary>
	static readonly Spring Fallback = new( new( 110, 85, 12500 ), new( 10, 7, 15 ), new( 160, 160, 20000 ), new( 30, 30, 20 ) );

	public static Spring Get( SourceGameMount mount, string name )
	{
		if ( _springs is not { Count: > 0 } ) _springs = Load( mount );
		return name is not null && _springs.TryGetValue( name, out var spring ) ? spring : Fallback;
	}

	static Dictionary<string, Spring> Load( SourceGameMount mount )
	{
		var springs = new Dictionary<string, Spring>( StringComparer.OrdinalIgnoreCase );
		const string path = "scripts/weapons/springs.txt";
		if ( mount is null || !mount.TryOpenContentFile( path, out var stream ) ) return springs;
		string text;
		using ( stream ) text = new System.IO.StreamReader( stream ).ReadToEnd();
		var root = VmtFile.ParseKeyValues( text, path, _ => { }, escapeSequences: false )
			.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "WeaponSprings", StringComparison.OrdinalIgnoreCase ) );
		foreach ( var block in root?.Children.Where( x => x.IsBlock ) ?? [] )
		{
			float Value( string key ) => float.TryParse( block.Values.GetValueOrDefault( key ), System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out var value ) ? value : 0;
			Vector3 Axes( string aim, string term ) => new( Value( $"{aim}_pitch_{term}" ), Value( $"{aim}_yaw_{term}" ), Value( $"{aim}_roll_{term}" ) );
			springs[block.Name] = new( Axes( "hipfire", "springConstant" ), Axes( "hipfire", "damping" ), Axes( "ADS", "springConstant" ), Axes( "ADS", "damping" ) );
		}
		return springs;
	}
}
