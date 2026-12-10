using System;

namespace Source1.Vtmb;

/// <summary>
/// The first-person hands Bloodlines draws with every gun. A weapon's <c>v_</c> model carries only the right arm's bones and no
/// fingers; the hands use the player's shared male or female model, which holds every
/// weapon's clips under that weapon's name (<c>pistol_glock_fire01</c> beside the Glock's <c>fire01</c>). Each clip the
/// view model starts, the hands start their match at the rate that keeps the two together. Both models are rooted at
/// <c>Camera01</c>, but the hands are authored about 68 units above the weapons, so they're moved to where the weapon's
/// <c>Camera01</c> is. They sit under the weapon's renderer, so they take its lens stretch and mirroring.
/// </summary>
[Title( "Bloodlines View Hands" )]
[Category( "Source 1" )]
public sealed class ViewHands : Component
{
	const string MaleHands = "models/hands/male/shared/v_shared_male_hands.mdl";
	const string FemaleHands = "models/hands/female/shared/v_shared_female_hands.mdl";
	const string FemalePlayerModels = "mount://vtmb/models/character/pc/female/";
	const string RootBone = "Camera01";

	[Property] public ViewModel View { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	/// <summary>The name the hands file this weapon's clips under: the view model's file name without <c>v_</c>.</summary>
	[Property] public string Prefix { get; set; }

	AnimationPlayer _player;
	Model _model;
	(string Name, bool Loop)[] _choices = [];
	ViewModel _subscribed;
	(string Clip, float Rate)? _started;
	(string Clip, float Rate)? _lastStarted;

	protected override void OnEnabled() => Subscribe();

	protected override void OnDisabled()
	{
		Unsubscribe();
		Release();
	}

	protected override void OnDestroy()
	{
		Unsubscribe();
		Release();
	}

	void Subscribe()
	{
		if ( _subscribed == View || !View.IsValid() ) return;
		Unsubscribe();
		View.ClipStarted += OnClipStarted;
		_subscribed = View;
	}

	void Unsubscribe()
	{
		if ( _subscribed.IsValid() ) _subscribed.ClipStarted -= OnClipStarted;
		_subscribed = null;
	}

	void OnClipStarted( string clip, float rate, bool restart )
	{
		if ( restart || _started?.Clip != clip )
			_started = _lastStarted = (clip, rate);
	}

	void Release()
	{
		_player?.Dispose();
		_player = null;
		_model = null;
	}

	protected override void OnUpdate()
	{
		Subscribe();
		var weapon = View?.Renderer;
		if ( !weapon.IsValid() || !Renderer.IsValid() || string.IsNullOrEmpty( Prefix ) )
			return;

		if ( GetComponent<MountedModel>() is { } mounted )
		{
			var wearer = View.GetComponentInParent<BaseCombatWeapon>()?.HolderRenderer?.Model;
			var path = HandsFor( wearer?.ResourcePath );
			if ( mounted.ModelPath != path )
				mounted.ChangeModel( path, keepVisible: true );
		}

		if ( Renderer.Model is not { IsError: false } model )
			return;
		if ( _model != model )
			Configure( model );

		// Drawn exactly as the weapon is: the overlay pass once the view model shows its first pose.
		Renderer.RenderOptions.Game = weapon.RenderOptions.Game;
		Renderer.RenderOptions.Overlay = weapon.RenderOptions.Overlay;
		Renderer.Enabled = weapon.Enabled && _choices.Length > 0;
		if ( _choices.Length == 0 )
			return;

		var initial = Match( _started?.Clip ) ?? _choices.FirstOrDefault( x => x.Loop ).Name ?? _choices[0].Name;
		if ( !_player.IsReady && !_player.Ensure( Renderer, _choices, initial ) )
			return;
		if ( _started is { } started )
		{
			_started = null;
			if ( Match( started.Clip ) is { } hands )
				_player.Play( hands, started.Rate * Duration( model, hands ) / Math.Max( Duration( weapon.Model, started.Clip ), 0.001f ), restart: true );
		}
		_player.Tick();
		Align( weapon );
	}

	void Configure( Model model )
	{
		Release();
		_model = model;
		_started ??= _lastStarted;
		var sequences = ModelSequences.Of( model );
		var prefix = $"{Prefix}_";
		_choices = model.AnimationClips().Keys.Where( x => x.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
			.Select( x => (x, sequences.Get( x )?.Looping == true) ).ToArray();
		// The hands' own animation events are the weapon's, which plays them already.
		_player = new AnimationPlayer { PlaysEventSound = _ => false };
	}

	/// <summary>
	/// The hands' clip for a weapon clip: the same name under the prefix, else one that matches without take numbers (the
	/// Anaconda's <c>reload01</c> is the hands' <c>anaconda_reload</c>).
	/// </summary>
	string Match( string clip )
	{
		if ( string.IsNullOrEmpty( clip ) ) return null;
		var prefix = $"{Prefix}_";
		return _choices.FirstOrDefault( x => x.Name.Equals( prefix + clip, StringComparison.OrdinalIgnoreCase ) ).Name
			?? _choices.FirstOrDefault( x => Base( x.Name[prefix.Length..] ).Equals( Base( clip ), StringComparison.OrdinalIgnoreCase ) ).Name;
	}

	/// <summary>A clip's name without its trailing take number: <c>fire01</c> is <c>fire</c>.</summary>
	static string Base( string name ) => name.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' );

	static float Duration( Model model, string clip ) =>
		model?.AnimationClips().TryGetValue( clip ?? "", out var animation ) == true ? animation.Duration : 0;

	static string HandsFor( string bodyPath ) =>
		bodyPath?.StartsWith( FemalePlayerModels, StringComparison.OrdinalIgnoreCase ) == true ? FemaleHands : MaleHands;

	/// <summary>Puts the hands' Camera01 on the weapon's, measured in the shared parent's space so the lens and mirror carry over.</summary>
	void Align( SkinnedModelRenderer weapon )
	{
		if ( !weapon.TryGetBoneTransform( RootBone, out var weaponRoot ) || !Renderer.TryGetBoneTransform( RootBone, out var handsRoot ) )
			return;
		var parent = Renderer.GameObject.Parent.WorldTransform;
		Renderer.LocalPosition += parent.PointToLocal( weaponRoot.Position ) - parent.PointToLocal( handsRoot.Position );
	}

	/// <summary>Adds the hands under a Bloodlines view model whose model is <paramref name="viewModel"/>.</summary>
	internal static void AddTo( ViewModel view, string viewModel )
	{
		var stem = Path.GetFileNameWithoutExtension( viewModel ).ToLowerInvariant();
		var hands = new GameObject( view.Renderer.GameObject, true, "hands" ) { NetworkMode = NetworkMode.Never };
		var renderer = hands.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = false;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		var model = hands.AddComponent<MountedModel>();
		model.MountName = "vtmb";
		model.ModelPath = MaleHands;
		model.FallbackModelPath = MaleHands;
		model.Renderer = renderer;
		var component = hands.AddComponent<ViewHands>();
		component.View = view;
		component.Renderer = renderer;
		component.Prefix = stem.StartsWith( "v_" ) ? stem[2..] : stem;
	}
}
