using System;

namespace Respawn.R5;

/// <summary>
/// Apex Legends viewmodel controller: layers additive idle/fire/crouch clips over <c>ads_in</c> (with crouched
/// ADS cell), drives Apex viewmodel pose parameters (ADS blend, crouch, sprint, velocity, charge, pitch),
/// plays additive jump/doublejump/land gestures, applies weapon attachment bodygroups, and picks
/// weighted random inspect animations.
/// </summary>
public sealed class ApexViewModel : ViewModel
{
	private const string DefaultSandboxHands = "weapons/shared/first_person/v_first_person_arms_human.vmdl";

	/// <summary>
	/// Uses Sandbox's first-person human arms retargeted onto Apex weapon animations instead of Legend arms.
	/// Enabled by default; toggleable live from the Apex Legends Q-menu settings tab.
	/// </summary>
	public static bool UseSandboxHands { get; set; } = true;

	protected override bool HasSeparateArms => true;

	protected override string DesiredHandsModel
	{
		get
		{
			if ( !ReplaceHands || !UseSandboxHands )
				return "";
			if ( !string.IsNullOrEmpty( HandsModel ) )
				return HandsModel;
			var convar = ConsoleSystem.GetValue( HandsVariable );
			if ( !string.IsNullOrEmpty( convar ) && convar.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) && !convar.Contains( ".." ) )
				return convar;
			return DefaultSandboxHands;
		}
	}

	internal float AdsFraction { get; set; }
	internal float ZoomToggleFraction { get; set; }
	internal float MoveSpeed { get; set; }
	internal float SprintFraction { get; set; }
	internal float ChargeFraction { get; set; }
	internal bool IsCharging { get; set; }
	internal float AimPitch { get; set; }
	internal Vector3 LocalVelocity { get; set; }

	private readonly record struct InspectChoice( string Name, int Weight, bool WantsCrouch, bool WantsSprint );

	private string _jumpClip;
	private string _doubleJumpClip;
	private string _landLowClip;
	private string _landMedClip;
	private string _landHighClip;
	private string _landClip;
	private string _chargeClip;
	private string _chargeAdsClip;
	private bool _chargeHasAdsBlend;
	private string _rechamberClip;
	private string _barrelSpinClip;
	private string _zoomOpticClip;
	private string _idleClip;
	private bool _adsSecondaryIsZoomToggle;
	private bool _rechamberPending;
	private float _rechamberDelay;
	private TimeSince _sinceShotFired;
	private readonly List<InspectChoice> _inspects = [];
	private string _drawFirstClip;
	private bool _playedFirstDraw;
	private Model _bodyGroupsModel;
	private string _currentArmsPath;
	private ApexAttachmentDef _optic;
	private ApexAttachmentDef _barrel;
	private ApexAttachmentDef _laser;
	private bool _sniperScopeActive;
	internal bool IsSniperScopeActive => _sniperScopeActive;

	private sealed class SpawnedInspectProp
	{
		public GameObject Object;
		public SkinnedModelRenderer Renderer;
		public AnimationPlayer Player;
		public string Sequence;
		public bool Started;
	}

	private readonly Dictionary<string, SpawnedInspectProp> _spawnedProps = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, List<GameObject>> _activeEffects = new( StringComparer.OrdinalIgnoreCase );
	private readonly HashSet<string> _tempBodyGroups = new( StringComparer.OrdinalIgnoreCase );
	private bool _hiddenByAnimEvent;
	private string _eventClip;
	private bool _eventClipIsInspect;

	internal override AnimationPlayer CreatePlayer( ModelSequences sequences, string idle )
	{
		_idleClip = !string.IsNullOrEmpty( idle ) ? idle : Idle;
		var ads = sequences.FindActivity( "ACT_VM_ADS_IN" );
		var adsSeq = ads is not null ? sequences.Get( ads ) : null;
		// Most Apex guns store hip->ADS standing in cell 0 and hip->ADS crouched in cell 1.
		// Sheila stores unzoomed ADS in cell 0 and zoom-toggled holographic sight ADS in cell 1 (axis 0 = zoomToggleFrac)!
		_adsSecondaryIsZoomToggle = adsSeq?.BlendAxes is [{ Parameter: var adsAxis0 }, ..]
			&& adsAxis0.Equals( "zoomToggleFrac", StringComparison.OrdinalIgnoreCase )
			&& adsSeq.BlendGrid.Length >= 2;
		var adsCrouch = _adsSecondaryIsZoomToggle
			? adsSeq.BlendGrid[1]
			: (sequences.FindActivity( "ACT_VM_ADS_IN", ["crouch"] )
				?? (adsSeq is { BlendGrid.Length: >= 2 } ? adsSeq.BlendGrid[1] : null));

		_jumpClip = sequences.FindGesture( "ACT_VM_JUMP" ) ?? sequences.Get( "jump" )?.Name;
		_doubleJumpClip = sequences.FindGesture( "ACT_VM_DOUBLEJUMP" ) ?? sequences.Get( "doublejump" )?.Name;
		_landLowClip = sequences.FindGesture( "ACT_VM_LAND_LOW" ) ?? sequences.Get( "land_low" )?.Name;
		_landMedClip = sequences.FindGesture( "ACT_VM_LAND_MEDIUM" ) ?? sequences.Get( "land_med" )?.Name;
		_landHighClip = sequences.FindGesture( "ACT_VM_LAND_HIGH" ) ?? sequences.Get( "land_high" )?.Name;
		_landClip = sequences.FindGesture( "ACT_VM_LAND" ) ?? sequences.Get( "land" )?.Name;
		_chargeClip = sequences.FindActivity( "ACT_VM_CHARGE" )
			?? sequences.Get( "charge" )?.Name
			?? sequences.Get( "charge_02" )?.Name;
		_chargeAdsClip = sequences.Get( "charge_ads" )?.Name;
		var chargeSeq = !string.IsNullOrEmpty( _chargeClip ) ? sequences.Get( _chargeClip ) : null;
		_chargeHasAdsBlend = chargeSeq?.BlendAxes?.Any( a => string.Equals( a.Parameter, "ads_blend", StringComparison.OrdinalIgnoreCase ) ) == true;
		_rechamberClip = sequences.Get( "rechamber" )?.Name
			?? sequences.Get( "rechamber_regrip" )?.Name
			?? sequences.FindActivity( "ACT_VM_RECHAMBER" );
		_barrelSpinClip = sequences.Get( "barrel_spin_layer" )?.Name;
		_zoomOpticClip = sequences.Get( "zoom_optic_layer" )?.Name;

		CollectInspects( sequences );
		PrewarmSequenceAssets( sequences );

		_drawFirstClip = sequences.FindActivity( "ACT_VM_DRAWFIRST" )
			?? sequences.Get( "drawfirst" )?.Name;

		var gestures = new[] { _jumpClip, _doubleJumpClip, _landLowClip, _landMedClip, _landHighClip, _landClip }
			.Where( g => !string.IsNullOrEmpty( g ) )
			.Distinct( StringComparer.OrdinalIgnoreCase )
			.ToArray();

		var overlays = new Dictionary<string, IReadOnlyList<string>>( StringComparer.OrdinalIgnoreCase );
		if ( !string.IsNullOrEmpty( _barrelSpinClip ) )
			overlays["spin"] = [_barrelSpinClip];
		if ( !string.IsNullOrEmpty( _zoomOpticClip ) )
			overlays["zoom_optic"] = [_zoomOpticClip];

		return _apexPlayer = new()
		{
			DeltaBase = ads,
			DeltaBaseCrouch = adsCrouch,
			UseBlendGrids = ads is not null || sequences.All.Any( s => s.BlendGrid.Length > 0 ),
			UseDeltaGrids = ads is not null,
			Gestures = gestures,
			OverlayLayers = overlays,
			TimeControlledOverlays = !string.IsNullOrEmpty( _zoomOpticClip ) ? ["zoom_optic"] : [],
		};
	}

	private static readonly HashSet<string> _prewarmedProps = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> _prewarmedFx = new( StringComparer.OrdinalIgnoreCase );

	private static void PrewarmSequenceAssets( ModelSequences sequences )
	{
		if ( Application.IsDedicatedServer || sequences is null )
			return;
		var mount = Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount;
		if ( mount?.Assets is not { } assets )
			return;

		foreach ( var seq in sequences.All )
		{
			if ( seq.Events is not { Length: > 0 } events )
				continue;
			foreach ( var ev in events )
			{
				if ( string.IsNullOrEmpty( ev.Name ) || string.IsNullOrWhiteSpace( ev.Options ) )
					continue;
				if ( ev.Name.Equals( "AE_CL_CREATE_PROP", StringComparison.OrdinalIgnoreCase ) )
				{
					var parts = ev.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
					if ( parts.Length < 4 ) continue;
					string modelPath = null;
					string combinedSeqPath;
					if ( parts[1].EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) || parts[1].StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) )
					{
						modelPath = parts[1].Replace( '\\', '/' );
						combinedSeqPath = parts[3].Replace( '\\', '/' ).TrimStart( '/' );
					}
					else
					{
						combinedSeqPath = parts[3].Replace( '\\', '/' ).TrimStart( '/' );
						var slash = combinedSeqPath.LastIndexOf( '/' );
						var prefix = slash > 0 ? combinedSeqPath[..slash] : combinedSeqPath;
						modelPath = prefix.StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) ? prefix : $"mdl/{prefix}";
						if ( !modelPath.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) )
							modelPath += ".rmdl";
					}
					if ( string.IsNullOrEmpty( modelPath ) || !assets.TryGetModelGuid( modelPath, out _ ) )
					{
						var resolved = assets.ResolvePropModelForSequence( combinedSeqPath );
						if ( !string.IsNullOrEmpty( resolved ) && assets.TryGetModelGuid( resolved, out _ ) )
							modelPath = resolved;
						else
						{
							var alt = combinedSeqPath.StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) ? combinedSeqPath : $"mdl/{combinedSeqPath}";
							if ( !alt.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) ) alt += ".rmdl";
							modelPath = assets.TryGetModelGuid( alt, out _ ) ? alt : null;
						}
					}
					if ( !string.IsNullOrEmpty( modelPath ) && _prewarmedProps.Add( modelPath ) )
						_ = Model.Load( $"mount://r5/{modelPath}.vmdl" );
				}
				else if ( ev.Name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase )
					|| ev.Name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT_CFG", StringComparison.OrdinalIgnoreCase ) )
				{
					var fxName = ev.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
					if ( !string.IsNullOrEmpty( fxName ) && !fxName.Contains( "muzzle", StringComparison.OrdinalIgnoreCase )
						&& _prewarmedFx.Add( fxName ) && assets.HasEffect( fxName ) )
					{
						assets.LoadEffectTree( fxName );
					}
				}
				else if ( string.Equals( seq.Name, "rechamber", StringComparison.OrdinalIgnoreCase )
					&& (ev.Name.Equals( "AE_CL_PLAYSOUND", StringComparison.OrdinalIgnoreCase )
						|| ev.Name.Equals( "AE_SV_PLAYSOUND", StringComparison.OrdinalIgnoreCase )) )
				{
					var snd = ev.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
					if ( !string.IsNullOrEmpty( snd ) )
						ApexMilesPlayer.Preload( [snd] );
				}
			}
		}
	}

	private void CollectInspects( ModelSequences sequences )
	{
		_inspects.Clear();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var raw = new List<(string Name, int ActWeight, bool Crouch, bool Sprint)>();

		foreach ( var seq in sequences.All )
		{
			if ( string.IsNullOrWhiteSpace( seq.Name ) || seq.Name.EndsWith( "_TEMP", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var isInspectAct = string.Equals( seq.Activity, "ACT_VM_WEAPON_INSPECT", StringComparison.OrdinalIgnoreCase )
				|| string.Equals( seq.Activity, "ACT_VM_INSPECT", StringComparison.OrdinalIgnoreCase );
			var isInspectName = seq.Name.Contains( "inspect", StringComparison.OrdinalIgnoreCase )
				&& !seq.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
				&& !seq.Name.Contains( "loop", StringComparison.OrdinalIgnoreCase )
				&& !seq.Name.Contains( "out", StringComparison.OrdinalIgnoreCase );
			if ( !isInspectAct && !isInspectName )
				continue;
			if ( !seen.Add( seq.Name ) )
				continue;

			var mods = seq.ActivityModifiers ?? [];
			var wantsCrouch = mods.Any( m => m.Contains( "crouch", StringComparison.OrdinalIgnoreCase ) )
				|| seq.Name.Contains( "crouch", StringComparison.OrdinalIgnoreCase );
			var wantsSprint = mods.Any( m => m.Contains( "sprint", StringComparison.OrdinalIgnoreCase ) )
				|| seq.Name.Contains( "sprint", StringComparison.OrdinalIgnoreCase );
			raw.Add( (seq.Name, seq.ActivityWeight, wantsCrouch, wantsSprint) );
		}

		// Check whether the RMDL carries distinct authored ActivityWeight values; if all weights are identical (e.g. 0 or 1),
		// apply rarity weighting so standard inspects play most often while rare flourishes stay special.
		var hasDistinctWeights = raw.Select( r => r.ActWeight ).Where( w => w > 0 ).Distinct().Count() > 1;
		foreach ( var r in raw )
		{
			int weight;
			if ( hasDistinctWeights && r.ActWeight > 0 )
			{
				weight = r.ActWeight;
			}
			else
			{
				weight = InferInspectRarityWeight( r.Name );
			}
			_inspects.Add( new InspectChoice( r.Name, Math.Max( 1, weight ), r.Crouch, r.Sprint ) );
		}
	}

	private static int InferInspectRarityWeight( string name )
	{
		if ( name.Equals( "inspect", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "inspect_basic", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "inspect_generic", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "inspect_01", StringComparison.OrdinalIgnoreCase ) )
			return 100;
		if ( name.Contains( "ultra", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "secret", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "easter", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "nessie", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "portal", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "sweaty", StringComparison.OrdinalIgnoreCase ) )
			return 6;
		if ( name.Contains( "rare", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "special", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "insignia", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "fly", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "file", StringComparison.OrdinalIgnoreCase ) )
			return 18;
		return 45;
	}

	protected override IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences )
	{
		// Pre-register every inspect variant so AnimationPlayer can play any rolled clip.
		var yielded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var seq in sequences.All )
		{
			if ( string.IsNullOrWhiteSpace( seq.Name ) || seq.Name.EndsWith( "_TEMP", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var isInspect = string.Equals( seq.Activity, "ACT_VM_WEAPON_INSPECT", StringComparison.OrdinalIgnoreCase )
				|| string.Equals( seq.Activity, "ACT_VM_INSPECT", StringComparison.OrdinalIgnoreCase )
				|| (seq.Name.Contains( "inspect", StringComparison.OrdinalIgnoreCase )
					&& !seq.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
					&& !seq.Name.Contains( "loop", StringComparison.OrdinalIgnoreCase ));
			if ( isInspect && yielded.Add( seq.Name ) )
				yield return (seq.Name, false);
		}

		var drawFirst = sequences.FindActivity( "ACT_VM_DRAWFIRST" )
			?? sequences.Get( "drawfirst" )?.Name;
		if ( !string.IsNullOrEmpty( drawFirst ) && yielded.Add( drawFirst ) )
			yield return (drawFirst, false);

		var holster = sequences.FindActivity( "ACT_VM_HOLSTER" )
			?? sequences.Get( "holster" )?.Name;
		if ( !string.IsNullOrEmpty( holster ) && yielded.Add( holster ) )
			yield return (holster, false);

		var charge = sequences.FindActivity( "ACT_VM_CHARGE" )
			?? sequences.Get( "charge" )?.Name
			?? sequences.Get( "charge_02" )?.Name;
		if ( !string.IsNullOrEmpty( charge ) && yielded.Add( charge ) )
			yield return (charge, sequences.Get( charge )?.Looping ?? false);

		var chargeAds = sequences.Get( "charge_ads" )?.Name;
		if ( !string.IsNullOrEmpty( chargeAds ) && yielded.Add( chargeAds ) )
			yield return (chargeAds, sequences.Get( chargeAds )?.Looping ?? false);

		var rechamber = sequences.Get( "rechamber" )?.Name
			?? sequences.Get( "rechamber_regrip" )?.Name
			?? sequences.FindActivity( "ACT_VM_RECHAMBER" );
		if ( !string.IsNullOrEmpty( rechamber ) && yielded.Add( rechamber ) )
			yield return (rechamber, false);
	}

	internal void QueueRechamber( float delay = 0.16f )
	{
		if ( string.IsNullOrEmpty( _rechamberClip ) )
			return;
		_rechamberPending = true;
		_rechamberDelay = delay;
		_sinceShotFired = 0;
	}

	internal void CancelRechamber() => _rechamberPending = false;

	public override void OnReloadStart()
	{
		_rechamberPending = false;
		base.OnReloadStart();
	}

	protected override string IdleInteraction( string current, bool idle, float elapsed )
	{
		if ( _rechamberPending && !string.IsNullOrEmpty( _rechamberClip ) )
		{
			if ( _sinceShotFired >= _rechamberDelay || idle )
			{
				_rechamberPending = false;
				return _rechamberClip;
			}
			return null;
		}

		if ( IsCharging && !string.IsNullOrEmpty( _chargeClip ) )
		{
			// Do not stomp an active release/attack clip while it plays out.
			if ( !idle && !string.Equals( current, _chargeClip, StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( current, _chargeAdsClip, StringComparison.OrdinalIgnoreCase )
				&& (current?.StartsWith( "fire", StringComparison.OrdinalIgnoreCase ) == true) )
				return null;
			return !_chargeHasAdsBlend && AdsFraction > 0.5f && !string.IsNullOrEmpty( _chargeAdsClip ) ? _chargeAdsClip : _chargeClip;
		}

		if ( !IsCharging && (string.Equals( current, _chargeClip, StringComparison.OrdinalIgnoreCase )
			|| string.Equals( current, _chargeAdsClip, StringComparison.OrdinalIgnoreCase )) )
			return _idleClip;

		return null;
	}

	internal void SetAttachments( ApexAttachmentDef optic, ApexAttachmentDef barrel, ApexAttachmentDef laser )
	{
		_optic = optic;
		_barrel = barrel;
		_laser = laser;
		_sniperScopeActive = false;
		_bodyGroupsModel = null; // Force reapply on next frame / immediately.
		EnsureBodyGroupsApplied();
	}

	/// <summary>Swaps the first-person arms child model and material group to match the player's active Legend.</summary>
	internal void SetArmsModel( string armsPath, string materialGroup = "default" )
	{
		if ( string.IsNullOrEmpty( armsPath ) )
			return;
		var vmHands = GetComponent<ViewModelHands>();
		if ( UseSandboxHands && ReplaceHands && vmHands?.Failed != true )
			return;
		var armsObj = GameObject.Children.FirstOrDefault( c => c.Name.Equals( "arms", StringComparison.OrdinalIgnoreCase ) );
		if ( !armsObj.IsValid() )
			return;
		var mounted = armsObj.Components.Get<MountedModel>( true );
		var armsRenderer = armsObj.Components.Get<SkinnedModelRenderer>( true );
		if ( !mounted.IsValid() )
			return;

		armsObj.Enabled = !_sniperScopeActive;
		mounted.Enabled = true;
		if ( !string.Equals( _currentArmsPath, armsPath, StringComparison.OrdinalIgnoreCase )
			|| !string.Equals( mounted.ModelPath, armsPath, StringComparison.OrdinalIgnoreCase ) )
		{
			_currentArmsPath = armsPath;
			mounted.ChangeModel( armsPath, keepVisible: false );
		}
		if ( armsRenderer.IsValid() && armsRenderer.Model is { IsValid: true, IsError: false } mdl )
		{
			var resolved = ApexLegendBody.ResolveMaterialGroup( mdl, materialGroup );
			if ( armsRenderer.MaterialGroup != resolved )
			{
				armsRenderer.MaterialGroup = resolved;
				if ( armsRenderer.SceneObject.IsValid() && !string.IsNullOrEmpty( resolved ) )
					armsRenderer.SceneObject.SetMaterialGroup( resolved );
			}
		}
	}

	/// <summary>Locates the weapon's <see cref="MountedModel"/> on the Viewmodel child object (excluding the 1P arms child).</summary>
	internal static MountedModel FindWeaponMountedModel( Sandbox.BaseWeaponModel vm )
	{
		if ( !vm.IsValid() ) return null;
		if ( vm is ViewModel svm )
		{
			var onRenderer = svm.Renderer?.GameObject.Components.Get<MountedModel>( true );
			if ( onRenderer.IsValid() ) return onRenderer;
		}
		return vm.Components.GetAll<MountedModel>( FindMode.EverythingInSelfAndDescendants )
			.FirstOrDefault( m => m.IsValid() && !m.GameObject.Name.Equals( "arms", StringComparison.OrdinalIgnoreCase ) );
	}

	/// <summary>Swaps the viewmodel's mounted weapon model path (used by Sheila when mounting/dismounting a turret).</summary>
	internal void SetViewModelPath( string viewModelPath )
	{
		if ( string.IsNullOrEmpty( viewModelPath ) ) return;
		var mounted = FindWeaponMountedModel( this );
		if ( !mounted.IsValid() ) return;
		if ( !string.Equals( mounted.ModelPath, viewModelPath, StringComparison.OrdinalIgnoreCase ) )
		{
			mounted.ChangeModel( viewModelPath, keepVisible: false );
			_bodyGroupsModel = null;
		}
	}

	internal void EnsureBodyGroupsApplied()
	{
		if ( Renderer is not { IsValid: true, Model: { IsError: false } model } )
			return;
		if ( _bodyGroupsModel == model )
			return;
		_bodyGroupsModel = model;
		if ( Renderer.SceneObject.IsValid() )
		{
			Renderer.SceneObject.Flags.NeedsLightProbe = true;
			Renderer.SceneObject.Flags.NeedsEnvironmentMap = true;
		}
		var weaponData = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.WeaponData( WeaponClass );
		if ( weaponData is { Mods.Count: > 0 } )
			weaponData.ApplyGroups( Renderer, _optic, _barrel, _laser );
		else
			ApexAttachments.ApplyBodyGroups( Renderer, _optic, _barrel, _laser );

		// Never leave the camera-filling 3D ads_scopes lens ring active or magazine hidden on the hipfire viewmodel.
		var scopeGroup = weaponData?.Text( "bodygroup_ads_scope_name" ) ?? "ads_scopes";
		if ( !string.IsNullOrEmpty( scopeGroup ) && model.Parts.Get( scopeGroup ) is not null )
			Renderer.SetBodyGroup( scopeGroup, 0 );
		if ( model.Parts.Get( "ads_scopes" ) is not null )
			Renderer.SetBodyGroup( "ads_scopes", 0 );
		if ( model.Parts.Get( "MAINBODY" ) is not null )
			Renderer.SetBodyGroup( "MAINBODY", 0 );
		var clipBg = weaponData?.Text( "clip_bodygroup" );
		if ( !string.IsNullOrEmpty( clipBg ) && model.Parts.Get( clipBg ) is not null )
			Renderer.SetBodyGroup( clipBg, 0 );
	}

	private void UpdateSniperScope()
	{
		if ( Renderer is not { IsValid: true, Model: { IsError: false } model } )
			return;

		var data = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.WeaponData( WeaponClass );
		var opticMod = _optic is not null ? data?.Mod( _optic ) : null;
		var baseScopeSet = (int)(data?.Number( "bodygroup_ads_scope_set", 0f ) ?? 0f);
		var isSniperScope = _optic?.Reticle is ApexOpticReticle.Sniper6x or ApexOpticReticle.Sniper4x8x or ApexOpticReticle.DigiSniper4x10x
			|| baseScopeSet > 0
			|| string.Equals( WeaponClass, "mp_weapon_sniper", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( WeaponClass, "mp_ability_sniper_ult", StringComparison.OrdinalIgnoreCase );

		var scopeGroup = data?.Text( "bodygroup_ads_scope_name" ) ?? "ads_scopes";
		var scopeSet = (int)(opticMod?.Number( "bodygroup_ads_scope_set", -1f ) ?? -1f);
		if ( scopeSet < 0 )
			scopeSet = baseScopeSet;
		if ( scopeSet <= 0 && isSniperScope )
		{
			scopeSet = _optic?.Reticle switch
			{
				ApexOpticReticle.DigiSniper4x10x => 1,
				ApexOpticReticle.Sniper6x => 2,
				_ => 3,
			};
		}

		var scopeFrac = opticMod?.Number( "zoom_scope_frac_start", data?.Number( "zoom_scope_frac_start", 0.70f ) ?? 0.70f )
			?? data?.Number( "zoom_scope_frac_start", 0.70f ) ?? 0.70f;
		var wantScoped = isSniperScope && scopeSet > 0 && AdsFraction >= scopeFrac && model.Parts.Get( scopeGroup ) is not null;

		if ( wantScoped == _sniperScopeActive )
			return;
		_sniperScopeActive = wantScoped;

		var armsObj = GameObject.Children.FirstOrDefault( c => c.Name.Equals( "arms", StringComparison.OrdinalIgnoreCase ) );
		var armsRenderer = armsObj?.Components.Get<SkinnedModelRenderer>( true );
		var vmHands = GetComponent<ViewModelHands>();
		var hideLegendArms = wantScoped || HasReplacementHands || (UseSandboxHands && ReplaceHands && vmHands?.Failed != true);
		if ( armsObj.IsValid() )
			armsObj.Enabled = !hideLegendArms;
		if ( armsRenderer.IsValid() )
			armsRenderer.Enabled = !hideLegendArms;
		if ( vmHands.IsValid() )
			vmHands.Hide = wantScoped;

		if ( wantScoped )
		{
			Renderer.SetBodyGroup( scopeGroup, scopeSet );
			if ( model.Parts.Get( "MAINBODY" ) is not null )
				Renderer.SetBodyGroup( "MAINBODY", 1 );
			var clipBg = data?.Text( "clip_bodygroup" );
			if ( !string.IsNullOrEmpty( clipBg ) && model.Parts.Get( clipBg ) is not null )
				Renderer.SetBodyGroup( clipBg, (int)(data.Number( "clip_bodygroup_index_hidden", 1f )) );
			foreach ( var part in model.Parts.All )
			{
				var n = part.Name;
				if ( n.StartsWith( "scope_", StringComparison.OrdinalIgnoreCase )
					|| n.StartsWith( "sight_", StringComparison.OrdinalIgnoreCase )
					|| n.Equals( "CANTEDSIGHT", StringComparison.OrdinalIgnoreCase ) )
					Renderer.SetBodyGroup( n, 0 );
			}
		}
		else
		{
			_bodyGroupsModel = null;
			EnsureBodyGroupsApplied();
		}
	}

	internal override void UpdatePoseParameters( AnimationPlayer player )
	{
		EnsureBodyGroupsApplied();
		// Keep first-person arms synced with either retargeted Sandbox hands or the player's selected Legend arms.
		var vmHands = GetComponent<ViewModelHands>();
		var usingSandboxHands = HasReplacementHands || (UseSandboxHands && ReplaceHands && vmHands?.Failed != true);
		var armsObj = GameObject.Children.FirstOrDefault( c => c.Name.Equals( "arms", StringComparison.OrdinalIgnoreCase ) );
		var armsRenderer = armsObj?.Components.Get<SkinnedModelRenderer>( true );
		if ( armsObj.IsValid() )
			armsObj.Enabled = !usingSandboxHands && !_sniperScopeActive;
		if ( armsRenderer.IsValid() )
			armsRenderer.Enabled = !usingSandboxHands && !_sniperScopeActive;
		if ( vmHands.IsValid() )
			vmHands.Hide = _sniperScopeActive;
		if ( !usingSandboxHands )
		{
			var legDef = GetComponentInParent<PlayerController>( true )?.Components.Get<ApexLegendController>()?.Def
				?? ApexLegendCatalog.Get( ApexLegendController.LocalActiveLegend );
			SetArmsModel( legDef.ArmsModelPath, legDef.DefaultMaterialGroup );
		}

		// Swap to the authentic 3D ads_scopes housing + real RUI sniper reticle when scoped (matching Respawn's R2/R5 scope swap).
		UpdateSniperScope();

		if ( _eventClip is not null && !string.Equals( _eventClip, player.Current, StringComparison.OrdinalIgnoreCase ) )
		{
			// Only clear inspect props/temp effects when leaving an inspect clip; keep persistent draw/weapon FX (e.g. Thermite igniter).
			if ( _eventClipIsInspect || _spawnedProps.Count > 0 || _tempBodyGroups.Count > 0 || _hiddenByAnimEvent )
				ClearSpawnedAttachments( instant: false );
			else
				_eventClip = null;
		}
		TickSpawnedProps();
		player.SetLayerWeight( AnimationPlayer.DeltaBaseLayer, AdsFraction );
		player.SetLayerWeight( AnimationPlayer.DeltaBaseCrouchLayer, _adsSecondaryIsZoomToggle ? ZoomToggleFraction : CrouchFraction );
		player.SetPoseParameter( "ads_blend", AdsFraction );
		player.SetPoseParameter( "zoomToggleFrac", ZoomToggleFraction );
		player.SetPoseParameter( "crouchFraction", CrouchFraction );
		player.SetPoseParameter( "sprintfrac", SprintFraction );
		player.SetPoseParameter( "velocity", MoveSpeed );
		player.SetPoseParameter( "velocity_forward", LocalVelocity.x );
		player.SetPoseParameter( "velocity_right", LocalVelocity.y );
		player.SetPoseParameter( "velocity_up", LocalVelocity.z );
		player.SetPoseParameter( "aimPitch", AimPitch );
		player.SetPoseParameter( "chargeFraction", ChargeFraction );
		if ( !string.IsNullOrEmpty( _barrelSpinClip ) )
		{
			if ( ChargeFraction > 0.02f )
				player.PlayOverlay( "spin", _barrelSpinClip, rate: MathX.Lerp( 0.25f, 1.85f, ChargeFraction ), loop: true, weight: Math.Clamp( ChargeFraction * 2.5f, 0f, 1f ) );
			else
				player.StopOverlay( "spin" );
		}
		if ( !string.IsNullOrEmpty( _zoomOpticClip ) )
		{
			var opticCycle = Math.Clamp( ZoomToggleFraction, 0f, 1f );
			if ( opticCycle > 0.01f )
				player.SampleOverlay( "zoom_optic", _zoomOpticClip, opticCycle );
			else
				player.StopOverlay( "zoom_optic" );
		}
	}

	protected override bool OnCustomSequenceEvent( SourceModelSequenceData.Event e )
	{
		if ( string.IsNullOrEmpty( e.Name ) || !Renderer.IsValid() )
			return false;

		if ( e.Name.Equals( "AE_CL_CREATE_PROP", StringComparison.OrdinalIgnoreCase ) )
		{
			HandleCreateProp( e.Options );
			return true;
		}
		if ( e.Name.Equals( "AE_CL_DESTROY_PROP", StringComparison.OrdinalIgnoreCase )
			|| e.Name.Equals( "AE_CL_DELETE_PROP", StringComparison.OrdinalIgnoreCase ) )
		{
			var key = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
			if ( !string.IsNullOrEmpty( key ) )
				DestroySpawnedProp( key );
			return true;
		}
		if ( e.Name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase )
			|| e.Name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT_CFG", StringComparison.OrdinalIgnoreCase ) )
		{
			// Let ViewModel.Effects handle genuine muzzleflash events on firearms.
			var firstTok = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault() ?? "";
			if ( firstTok.Contains( "muzzle", StringComparison.OrdinalIgnoreCase ) )
				return false;
			HandleCreateParticle( e.Options, Renderer );
			return true;
		}
		if ( e.Name.Equals( "AE_CL_ADD_PARTICLE_EFFECT_CP", StringComparison.OrdinalIgnoreCase ) )
		{
			HandleAddParticleControlPoint( e.Options, Renderer );
			return true;
		}
		if ( e.Name.Equals( "AE_CL_STOP_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase ) )
		{
			var parts = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			if ( parts is { Length: >= 1 } )
			{
				var instant = parts.Any( p => p.Equals( "instantly", StringComparison.OrdinalIgnoreCase )
					|| p.Equals( "instant", StringComparison.OrdinalIgnoreCase ) );
				StopActiveEffect( parts[0], instant );
			}
			return true;
		}
		if ( e.Name.Equals( "AE_CL_BODYGROUP_SET_VALUE", StringComparison.OrdinalIgnoreCase ) )
		{
			var parts = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			if ( parts is { Length: >= 2 } && int.TryParse( parts[1], out var val ) )
			{
				Renderer.SetBodyGroup( parts[0], val );
				_tempBodyGroups.Add( parts[0] );
				_eventClip = CurrentClipName();
			}
			return true;
		}
		if ( e.Name.Equals( "AE_ENABLE_BODYGROUP", StringComparison.OrdinalIgnoreCase )
			|| e.Name.Equals( "AE_ENABLE_BODYGROUP_WINDOW", StringComparison.OrdinalIgnoreCase ) )
		{
			var bg = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
			if ( !string.IsNullOrEmpty( bg ) && Renderer.Model?.Parts.Get( bg ) is not null )
			{
				Renderer.SetBodyGroup( bg, 1 );
				_tempBodyGroups.Add( bg );
				_eventClip = CurrentClipName();
			}
			return true;
		}
		if ( e.Name.Equals( "AE_DISABLE_BODYGROUP", StringComparison.OrdinalIgnoreCase )
			|| e.Name.Equals( "AE_DISABLE_BODYGROUP_WINDOW", StringComparison.OrdinalIgnoreCase ) )
		{
			var bg = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
			if ( !string.IsNullOrEmpty( bg ) && Renderer.Model?.Parts.Get( bg ) is not null )
				Renderer.SetBodyGroup( bg, 0 );
			return true;
		}
		if ( e.Name.Equals( "AE_WPN_HIDE", StringComparison.OrdinalIgnoreCase ) )
		{
			Renderer.Enabled = false;
			_hiddenByAnimEvent = true;
			_eventClip = CurrentClipName();
			return true;
		}
		if ( e.Name.Equals( "AE_WPN_UNHIDE", StringComparison.OrdinalIgnoreCase ) )
		{
			Renderer.Enabled = true;
			_hiddenByAnimEvent = false;
			return true;
		}
		return false;
	}

	private GameObject ResolveRigTarget( SkinnedModelRenderer rig, string attachName )
	{
		if ( !rig.IsValid() ) return null;
		if ( string.IsNullOrEmpty( attachName ) || attachName.Equals( "NONE", StringComparison.OrdinalIgnoreCase ) )
			return rig.GameObject;
		var att = rig.GetAttachmentObject( attachName );
		if ( att.IsValid() ) return att;
		if ( rig == Renderer && MergedRenderer is { IsValid: true } merged )
		{
			att = merged.GetAttachmentObject( attachName );
			if ( att.IsValid() ) return att;
		}
		var bone = rig.GetBoneObject( attachName );
		if ( bone.IsValid() ) return bone;
		return rig.GameObject;
	}

	private void HandleCreateProp( string options )
	{
		if ( string.IsNullOrWhiteSpace( options ) || !Renderer.IsValid() )
			return;
		var parts = options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < 4 )
			return;

		var key = parts[0];
		string attachment;
		string modelPath = null;
		string seqName = null;
		string combinedSeqPath = null;

		if ( parts[1].EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) || parts[1].StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) )
		{
			// Explicit format: <key> <mdl/...rmdl> <attachment> <animseq/...rseq>
			modelPath = parts[1].Replace( '\\', '/' );
			attachment = parts[2];
			combinedSeqPath = parts[3].Replace( '\\', '/' ).TrimStart( '/' );
			seqName = System.IO.Path.GetFileNameWithoutExtension( combinedSeqPath );
		}
		else
		{
			// Modern Apex format: <key> <flags> <attachment> <props/dir/model_name/seq_name> ...
			attachment = parts[2];
			combinedSeqPath = parts[3].Replace( '\\', '/' ).TrimStart( '/' );
			var slash = combinedSeqPath.LastIndexOf( '/' );
			if ( slash > 0 )
			{
				var prefix = combinedSeqPath[..slash];
				seqName = combinedSeqPath[(slash + 1)..];
				modelPath = prefix.StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) ? prefix : $"mdl/{prefix}";
				if ( !modelPath.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) )
					modelPath += ".rmdl";
			}
			else
			{
				modelPath = combinedSeqPath.StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) ? combinedSeqPath : $"mdl/{combinedSeqPath}";
				if ( !modelPath.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) )
					modelPath += ".rmdl";
			}
		}

		// Verify model exists in mounted ApexAssets — if naive path fails, resolve via exact aseq -> mdl_ reverse index!
		var mount = Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount;
		if ( mount?.Assets is not { } assets )
			return;
		if ( string.IsNullOrEmpty( modelPath ) || !assets.TryGetModelGuid( modelPath, out _ ) )
		{
			var resolved = assets.ResolvePropModelForSequence( combinedSeqPath );
			if ( !string.IsNullOrEmpty( resolved ) && assets.TryGetModelGuid( resolved, out _ ) )
			{
				modelPath = resolved;
			}
			else
			{
				// Fallback: sometimes the 4th token is the direct model path without a trailing sequence name.
				var alt = combinedSeqPath;
				if ( !alt.StartsWith( "mdl/", StringComparison.OrdinalIgnoreCase ) ) alt = $"mdl/{alt}";
				if ( !alt.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) ) alt += ".rmdl";
				if ( !assets.TryGetModelGuid( alt, out _ ) )
					return;
				modelPath = alt;
				seqName = null;
			}
		}

		var model = Model.Load( $"mount://r5/{modelPath}.vmdl" );
		if ( model is not { IsValid: true, IsError: false } )
			return;

		DestroySpawnedProp( key );

		var parent = ResolveRigTarget( Renderer, attachment ) ?? Renderer.GameObject;
		if ( !parent.IsValid() )
			return;

		var go = new GameObject( parent, true, $"r5_inspect_prop_{key}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		go.LocalScale = Vector3.One;

		var sr = go.AddComponent<SkinnedModelRenderer>();
		sr.Model = model;
		sr.RenderType = ModelRenderer.ShadowRenderType.Off;
		sr.RenderOptions.Game = false;
		sr.RenderOptions.Overlay = true;
		sr.UseAnimGraph = false;

		var prop = new SpawnedInspectProp { Object = go, Renderer = sr, Sequence = seqName };
		if ( model.GetData<SourceModelSequenceData[]>() is { Length: > 0 } )
		{
			var sequences = ModelSequences.Of( model );
			var targetClip = !string.IsNullOrEmpty( seqName )
				? sequences.All.FirstOrDefault( s => s.Name.Equals( seqName, StringComparison.OrdinalIgnoreCase )
					|| s.Name.EndsWith( $"/{seqName}", StringComparison.OrdinalIgnoreCase ) )?.Name
					?? sequences.All.FirstOrDefault( s => s.Name.Contains( seqName, StringComparison.OrdinalIgnoreCase ) )?.Name
				: null;
			targetClip ??= sequences.All.FirstOrDefault( s => s.Name.Contains( "inspect", StringComparison.OrdinalIgnoreCase ) )?.Name
				?? sequences.All.FirstOrDefault()?.Name;
			if ( !string.IsNullOrEmpty( targetClip ) )
			{
				prop.Sequence = targetClip;
				prop.Player = new AnimationPlayer();
				prop.Player.EventFired += ev => OnPropSequenceEvent( sr, ev );
				prop.Player.Ensure( sr, [(targetClip, false)], targetClip );
			}
		}

		_spawnedProps[key] = prop;
		_eventClip = CurrentClipName();
	}

	private void OnPropSequenceEvent( SkinnedModelRenderer propRenderer, SourceModelSequenceData.Event e )
	{
		if ( string.IsNullOrEmpty( e.Name ) || !propRenderer.IsValid() )
			return;
		if ( e.Name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase )
			|| e.Name.Equals( "AE_CL_CREATE_PARTICLE_EFFECT_CFG", StringComparison.OrdinalIgnoreCase ) )
		{
			HandleCreateParticle( e.Options, propRenderer );
		}
		else if ( e.Name.Equals( "AE_CL_ADD_PARTICLE_EFFECT_CP", StringComparison.OrdinalIgnoreCase ) )
		{
			HandleAddParticleControlPoint( e.Options, propRenderer );
		}
		else if ( e.Name.Equals( "AE_CL_STOP_PARTICLE_EFFECT", StringComparison.OrdinalIgnoreCase ) )
		{
			var parts = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			if ( parts is { Length: >= 1 } )
			{
				var instant = parts.Any( p => p.Equals( "instantly", StringComparison.OrdinalIgnoreCase )
					|| p.Equals( "instant", StringComparison.OrdinalIgnoreCase ) );
				StopActiveEffect( parts[0], instant );
			}
		}
		else if ( e.Name.Equals( "AE_CL_PLAYSOUND", StringComparison.OrdinalIgnoreCase )
			|| e.Name.Equals( "AE_SV_PLAYSOUND", StringComparison.OrdinalIgnoreCase ) )
		{
			var sound = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
			if ( !string.IsNullOrEmpty( sound ) )
				ApexMilesPlayer.Play( sound, GameObject, world: false );
		}
	}

	private void HandleCreateParticle( string options, SkinnedModelRenderer rig )
	{
		if ( string.IsNullOrWhiteSpace( options ) || !rig.IsValid() )
			return;
		var parts = options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length == 0 )
			return;
		var fxName = parts[0];
		if ( fxName.Contains( "muzzle", StringComparison.OrdinalIgnoreCase ) )
			return;

		string attachName = null;
		var followAnchor = true;
		for ( var i = 1; i < parts.Length; i++ )
		{
			if ( parts[i].Equals( "start_at_attachment", StringComparison.OrdinalIgnoreCase )
				|| parts[i].Equals( "start_at_origin", StringComparison.OrdinalIgnoreCase ) )
			{
				followAnchor = false;
				if ( i + 1 < parts.Length ) attachName = parts[i + 1];
				break;
			}
			if ( parts[i].Contains( "attachment", StringComparison.OrdinalIgnoreCase ) )
			{
				followAnchor = true;
				if ( i + 1 < parts.Length ) attachName = parts[i + 1];
				break;
			}
		}

		// First-person overlay effects render in viewmodel space, so anchor directly to the viewmodel attachment
		// (NOT EffectAnchor which projects into world camera FOV) and simulate trails inside Renderer.GameObject!
		var target = ResolveRigTarget( rig, attachName ) ?? rig.GameObject;
		if ( !target.IsValid() )
			return;

		if ( ApexEffects.AttachAnimatedEffect( fxName, target, firstPerson: true, spaceRoot: Renderer.GameObject, followAnchor: followAnchor ) is { } fxGo )
		{
			if ( !_activeEffects.TryGetValue( fxName, out var list ) )
				_activeEffects[fxName] = list = [];
			list.RemoveAll( g => !g.IsValid() );
			list.Add( fxGo );
			_eventClip = CurrentClipName();
		}
	}

	private void HandleAddParticleControlPoint( string options, SkinnedModelRenderer rig )
	{
		if ( string.IsNullOrWhiteSpace( options ) || !rig.IsValid() )
			return;
		var parts = options.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length < 4 || !int.TryParse( parts[1], out var cpIndex ) )
			return;

		var fxName = parts[0];
		var attachName = parts[3];
		var target = ResolveRigTarget( rig, attachName );
		if ( !target.IsValid() )
			return;

		if ( !_activeEffects.TryGetValue( fxName, out var list ) )
			return;
		for ( var i = list.Count - 1; i >= 0; i-- )
		{
			var go = list[i];
			if ( !go.IsValid() ) continue;
			if ( go.Components.Get<ApexVfxPlayer>() is { IsValid: true } vfx )
			{
				vfx.SetControlPoint( cpIndex, target );
				break;
			}
		}
	}

	private void StopActiveEffect( string fxName, bool instant )
	{
		if ( !_activeEffects.TryGetValue( fxName, out var list ) )
			return;
		foreach ( var go in list )
		{
			if ( !go.IsValid() ) continue;
			if ( !instant && go.Components.Get<ApexVfxPlayer>() is { IsValid: true } vfx )
				vfx.StopEmission( instant: false );
			else
				go.Destroy();
		}
		_activeEffects.Remove( fxName );
	}

	private void DestroySpawnedProp( string key )
	{
		if ( !_spawnedProps.TryGetValue( key, out var prop ) )
			return;
		prop.Player?.Dispose();
		if ( prop.Object.IsValid() )
			prop.Object.Destroy();
		_spawnedProps.Remove( key );
	}

	private void ClearSpawnedAttachments( bool instant = false )
	{
		foreach ( var prop in _spawnedProps.Values )
		{
			prop.Player?.Dispose();
			if ( prop.Object.IsValid() )
				prop.Object.Destroy();
		}
		_spawnedProps.Clear();

		foreach ( var list in _activeEffects.Values )
		{
			foreach ( var go in list )
			{
				if ( !go.IsValid() ) continue;
				if ( !instant && go.Components.Get<ApexVfxPlayer>() is { IsValid: true } vfx )
					vfx.StopEmission( instant: false );
				else
					go.Destroy();
			}
		}
		_activeEffects.Clear();

		if ( Renderer.IsValid() )
		{
			foreach ( var bg in _tempBodyGroups )
			{
				if ( Renderer.Model?.Parts.Get( bg ) is not null )
					Renderer.SetBodyGroup( bg, 0 );
			}
			if ( _hiddenByAnimEvent )
				Renderer.Enabled = true;
		}
		_tempBodyGroups.Clear();
		_hiddenByAnimEvent = false;
		_eventClip = null;
		_eventClipIsInspect = false;
	}

	private void TickSpawnedProps()
	{
		if ( _spawnedProps.Count == 0 )
			return;
		foreach ( var prop in _spawnedProps.Values )
		{
			if ( !prop.Object.IsValid() || prop.Player is null || string.IsNullOrEmpty( prop.Sequence ) )
				continue;
			if ( !prop.Started )
			{
				if ( prop.Player.Ensure( prop.Renderer, [(prop.Sequence, false)], prop.Sequence ) && prop.Player.IsReady )
				{
					prop.Started = true;
					prop.Player.Play( prop.Sequence );
				}
			}
			prop.Player.Tick();
		}
	}

	private string CurrentClipName() => _apexPlayer?.Current ?? _lastInspectClip;
	private string _lastInspectClip;

	private AnimationPlayer _apexPlayer;

	protected override void OnDisabled()
	{
		_rechamberPending = false;
		if ( _sniperScopeActive )
		{
			_sniperScopeActive = false;
			_bodyGroupsModel = null;
			EnsureBodyGroupsApplied();
		}
		if ( GetComponent<ViewModelHands>() is { } vmHands )
			vmHands.Hide = false;
		GameObject.Tags.Set( "sniper_scoped", false );
		_apexPlayer?.StopInspectAudio();
		ClearSpawnedAttachments( instant: true );
		base.OnDisabled();
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		// Sync all attached first-person weapon VFX AFTER ViewModel.OnPreRender() finalizes camera & bone poses.
		if ( _activeEffects.Count == 0 )
			return;
		foreach ( var list in _activeEffects.Values )
		{
			foreach ( var go in list )
			{
				if ( !go.IsValid() ) continue;
				if ( go.Components.Get<ApexVfxPlayer>() is { IsValid: true } vfx )
					vfx.SyncRenderGeometry();
				else if ( go.Components.Get<ApexParticleEmitter>() is { IsValid: true } em )
					em.SyncToAnchor();
			}
		}
	}

	protected override void OnDestroy()
	{
		ClearSpawnedAttachments( instant: true );
		base.OnDestroy();
	}

	/// <summary>Plays the first-time draw flourish once per equip if the model has one.</summary>
	internal bool TryPlayFirstDraw()
	{
		if ( _playedFirstDraw || string.IsNullOrEmpty( _drawFirstClip ) )
			return false;
		_playedFirstDraw = true;
		PlaySequence( _drawFirstClip );
		return true;
	}

	internal void PlayJump( bool isDouble = false )
	{
		var clip = isDouble ? (_doubleJumpClip ?? _jumpClip) : _jumpClip;
		if ( !string.IsNullOrEmpty( clip ) )
			PlayGesture( clip );
	}

	internal void PlayLand( float fallSpeed )
	{
		var clip = fallSpeed switch
		{
			> 520f => _landHighClip ?? _landMedClip ?? _landClip ?? _landLowClip,
			> 260f => _landMedClip ?? _landClip ?? _landLowClip,
			_ => _landLowClip ?? _landClip ?? _landMedClip,
		};
		if ( !string.IsNullOrEmpty( clip ) )
			PlayGesture( clip );
	}

	/// <summary>Plays a weighted random inspect animation respecting crouch/sprint modifiers and sequence weights.</summary>
	internal bool PlayInspect( bool crouched = false, bool sprinting = false )
	{
		if ( _inspects.Count == 0 )
			return false;

		var pool = _inspects.Where( i =>
			(!i.WantsCrouch || crouched) && (!i.WantsSprint || sprinting) ).ToList();
		if ( pool.Count == 0 )
			pool = _inspects;

		var totalWeight = 0;
		foreach ( var item in pool )
			totalWeight += item.Weight;

		var roll = Random.Shared.Int( 0, Math.Max( 1, totalWeight ) - 1 );
		var acc = 0;
		var chosen = pool[0].Name;
		foreach ( var item in pool )
		{
			acc += item.Weight;
			if ( roll < acc )
			{
				chosen = item.Name;
				break;
			}
		}

		ClearSpawnedAttachments();
		_lastInspectClip = chosen;
		_eventClip = chosen;
		_eventClipIsInspect = true;
		PlaySequence( chosen );
		return true;
	}
}
