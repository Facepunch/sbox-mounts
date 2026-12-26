using System;

namespace Respawn;

/// <summary>Retargets mounted Source viewmodel bones onto sandbox's first-person hands.</summary>
[Title( "Respawn View Model Hands" )]
[Category( "Respawn" )]
public sealed class ViewModelHands : Component
{
	[Property] public SkinnedModelRenderer Source { get; set; }
	SkinnedModelRenderer _hands;
	ViewModelHandRig _rig;
	Model _failedModel;
	string _handsPath;
	bool _loading;
	readonly List<int> _handMaterials = new();
	bool _mirrored;
	AnimationPlayer _player;
	bool _waitingForPose;
	bool _renderGame;
	bool _renderOverlay;

	/// <summary>HL2's v_hand sheet, or the arms built into Counter-Strike: Source's own viewmodels.</summary>
	static bool IsGlove( Material material ) => material.Name.Contains( "/v_hand/" ) || material.Name.Contains( "/v_models/hands/" );

	/// <summary>The viewmodel is drawn mirrored (see <see cref="ViewModel"/>); the hands are then fitted to its mirror image.</summary>
	bool SourceMirrored => Source.GameObject.LocalScale.y < 0;

	/// <summary>Hides the first mounted glove material and returns its slot, or -1.</summary>
	public static int HideOriginalHands( SkinnedModelRenderer renderer )
	{
		var slot = Array.FindIndex( renderer.Model.Materials.ToArray(), IsGlove );
		if ( slot >= 0 && !renderer.Materials.HasOverride( slot ) )
			renderer.Materials.SetOverride( slot, HiddenHandsMaterial() );
		return slot;
	}

	void HideOriginalHands()
	{
		Material hidden = null;
		var slot = 0;
		foreach ( var material in Source.Model.Materials )
		{
			if ( IsGlove( material ) && !Source.Materials.HasOverride( slot ) )
			{
				hidden ??= HiddenHandsMaterial();
				Source.Materials.SetOverride( slot, hidden );
				_handMaterials.Add( slot );
			}
			slot++;
		}
	}

	static Material HiddenHandsMaterial()
	{
		var hidden = Material.Create( "hidden_viewmodel_hands", "shaders/complex.shader" );
		hidden.SetFeature( "F_ALPHA_TEST", 1 );
		hidden.Set( "g_tColor", Texture.Transparent );
		return hidden;
	}

	protected override void OnDisabled()
	{
		Release();
		_failedModel = null;
	}

	internal bool HasReplacement => _hands.IsValid() && _player is not null;
	internal bool Failed => _failedModel.IsValid() && Source.IsValid() && _failedModel == Source.Model;
	internal bool Hide { get; set; }

	/// <summary>Wait for the replacement renderer so both graphs can start on the same frame.</summary>
	internal bool Prepare( bool separateArms, string handsModel = null )
	{
		if ( !Active || !Source.IsValid() || !Source.Model.IsValid() || Source.Model.IsError ) return true;
		var targetHands = !string.IsNullOrEmpty( handsModel ) ? handsModel : ViewModel.HandsModel;
		var stale = _rig?.SourceModel != Source.Model || _mirrored != SourceMirrored || _player is null;
		if ( !_loading && (_handsPath != targetHands || _failedModel != Source.Model && stale) ) _ = Configure( separateArms, targetHands );
		if ( _hands.IsValid() )
		{
			_hands.Enabled = Source.Enabled;
			if ( !_waitingForPose )
			{
				_hands.RenderOptions.Game = !Hide && _renderGame;
				_hands.RenderOptions.Overlay = !Hide && _renderOverlay;
			}
		}
		return Hide || _failedModel == Source.Model || !_loading && _hands.IsValid() && _hands.SceneModel.IsValid();
	}

	async Task Configure( bool separateArms, string targetHands )
	{
		_loading = true;
		_handsPath = targetHands;
		_failedModel = null;
		if ( !_waitingForPose )
		{
			_renderGame = Source.RenderOptions.Game;
			_renderOverlay = Source.RenderOptions.Overlay;
		}
		Source.RenderOptions.Game = false;
		Source.RenderOptions.Overlay = false;
		_waitingForPose = true;
		var configured = false;
		var source = Source;
		var model = source.Model;
		_mirrored = SourceMirrored;
		bool IsCurrent() => _waitingForPose && Active && source.IsValid() && Source == source && source.Model == model
			&& _mirrored == SourceMirrored && _handsPath == targetHands;
		try
		{
			var arms = await ModelLoader.LoadAsync( _handsPath );
			// Separate-arm weapons animate the hand skeleton directly. Embedded gloves can
			// collapse joints into the weapon mesh and need reference fingers and wrists.
			var mountName = MountContent.Of( model );
			var hasApexHands = model.Bones.GetBone( "def_l_wrist" ) is not null || model.Bones.GetBone( "def_r_wrist" ) is not null;
			var articulated = (model.Bones.GetBone( "ValveBiped.Bip01_L_Finger42" ) is not null
				&& model.Bones.GetBone( "ValveBiped.Bip01_R_Finger42" ) is not null)
				|| (model.Bones.GetBone( "def_l_wrist" ) is not null && model.Bones.GetBone( "def_r_wrist" ) is not null);
			var reference = separateArms || articulated ? model : await ModelLoader.LoadAsync( $"mount://{mountName}/models/weapons/v_grenade.mdl.vmdl" );
			var wristReference = separateArms || articulated ? model : await ModelLoader.LoadAsync( $"mount://{mountName}/models/weapons/v_pistol.mdl.vmdl" );
			// Disabling the component releases the pending pose even if the same model is re-equipped.
			if ( !IsCurrent() ) return;
			var hasHands = hasApexHands || model.Bones.GetBone( "ValveBiped.Bip01_L_Hand" ) is not null || model.Bones.GetBone( "ValveBiped.Bip01_R_Hand" ) is not null;
			if ( (separateArms && !hasHands) || arms.IsError || reference.IsError || wristReference.IsError ) return;
			// Not the citizen arms these are fitted to: keep the gloves.
			if ( arms.Bones.GetBone( "hand_L" ) is null || arms.Bones.GetBone( "hand_R" ) is null || arms.Bones.GetBone( "arm_lower_L" ) is null || arms.Bones.GetBone( "arm_lower_R" ) is null ) return;
			Release( restoreVisibility: false );
			// Our own arm mesh is never drawn mirrored: it takes the mirrored pose on the opposite arm instead.
			var go = new GameObject( _mirrored ? Source.GameObject.Parent : Source.GameObject, true, "Sandbox hands" );
			if ( _mirrored ) go.LocalTransform = Source.LocalTransform.WithScale( 1 );
			go.NetworkMode = NetworkMode.Never;
			_hands = go.AddComponent<SkinnedModelRenderer>();
			_hands.Model = arms;
			_hands.BodyGroups = arms.Parts.DefaultMask;
			_hands.UseAnimGraph = false;
			_hands.CreateBoneObjects = false;
			_hands.RenderOptions.Game = false;
			_hands.RenderOptions.Overlay = false;

			_hands.RenderType = ModelRenderer.ShadowRenderType.Off;
			_rig = ViewModelHandRig.Get( model, arms, reference, wristReference, _mirrored, separateArms );
			_player = new AnimationPlayer { GripHands = _rig.GripHands };
			HideOriginalHands();
			configured = true;
		}
		catch ( Exception e ) { Log.Trace( $"Couldn't retarget HL2 hands: {e.Message}" ); }
		finally
		{
			_loading = false;
			if ( !configured && IsCurrent() )
			{
				// A mount may omit the reference hand mesh. Restore the authored
				// viewmodel once, rather than hiding the weapon and retrying every frame.
				Release();
				_failedModel = model;
			}
		}
	}

	internal void Animate( AnimationPlayer weapon, (string Name, bool Loop)[] choices )
	{
		if ( _loading || _player is null || !_hands.IsValid() || !_hands.SceneModel.IsValid() ) return;
		if ( !_player.IsReady )
		{
			_player.UseBlendGrids = weapon.UseBlendGrids && (_rig.GripHands.Count > 0 || weapon.ActionLayers.Count > 0 || !string.IsNullOrEmpty( weapon.DeltaBase ));
			_player.UseDeltaGrids = weapon.UseDeltaGrids;
			_player.DeltaBase = weapon.DeltaBase;
			_player.DeltaBaseCrouch = weapon.DeltaBaseCrouch;
			_player.Gestures = weapon.Gestures;
			_player.OverlayLayers = weapon.OverlayLayers;
			_player.TimeControlledOverlays = weapon.TimeControlledOverlays;
			_player.ActionLayers = weapon.ActionLayers;
			_player.ActionBase = weapon.ActionBase;
		}
		if ( !_player.IsReady && !_player.Ensure( _hands, choices, weapon.Current, _rig.SourceModel, _rig.Skeleton, _rig.Retarget ) ) return;
		weapon.ApplySequence( _hands, snap: _waitingForPose );
		if ( _hands.SceneObject.IsValid() )
		{
			_hands.SceneObject.Flags.NeedsLightProbe = true;
			_hands.SceneObject.Flags.NeedsEnvironmentMap = true;
		}
		if ( _waitingForPose && !_loading )
		{
			Source.RenderOptions.Game = _renderGame;
			Source.RenderOptions.Overlay = _renderOverlay;
			_hands.RenderOptions.Game = !Hide && _renderGame;
			_hands.RenderOptions.Overlay = !Hide && _renderOverlay;
			_waitingForPose = false;
		}
		else if ( !_waitingForPose )
		{
			_hands.RenderOptions.Game = !Hide && _renderGame;
			_hands.RenderOptions.Overlay = !Hide && _renderOverlay;
		}
	}

	void Release( bool restoreVisibility = true )
	{
		_player?.Dispose();
		_player = null;
		_rig = null;
		if ( Source.IsValid() && _waitingForPose && restoreVisibility )
		{
			Source.RenderOptions.Game = _renderGame;
			Source.RenderOptions.Overlay = _renderOverlay;
			_waitingForPose = false;
		}
		if ( Source.IsValid() )
			foreach ( var slot in _handMaterials ) Source.Materials.SetOverride( slot, null );
		_handMaterials.Clear();
		if ( _hands.IsValid() ) _hands.GameObject.Destroy();
	}

	protected override void OnDestroy() => Release();
}
