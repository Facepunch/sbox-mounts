using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>A mesh of an effect, such as the glow of a thruster. Its size and its material change over its life.</summary>
public sealed class FxDecoration : FxElement
{
	/// <summary>How long it takes to fade when the game does not say how it ends.</summary>
	const float FadeOutTime = 0.25f;

	/// <summary>Guns show the same meshes with every shot.</summary>
	static readonly FxCache<string, Model> _models = new();

	/// <summary>A value of the material, or the size, that changes over time.</summary>
	sealed record Fade( string Parameter, int Slot, float Delay, float Length, float From, float Multiplier, float FadeIn, float FadeOut, FxCurve Curve, bool IsScale, bool IsLast, bool IsRepeating )
	{
		public static Fade Read( PropertyNode node )
		{
			var (fadeIn, fadeOut) = node["FadeRange"]?.Range ?? (0, 0);
			return new( node["Parameter"]?.Value?.Trim( '"' ) ?? "", (int)(node["Slot"]?.Number ?? -1), node["Delay"]?.Number ?? 0, node["TimeLength"]?.Number ?? 1, node["BaseValue"]?.Number ?? 0, node["Multiplier"]?.Number ?? 1,
				fadeIn, fadeOut, FxCurve.Read( node["FadeCurve"] ), node["IsMeshScale"]?.Number is > 0, node["DestroyWhenComplete"]?.Number is > 0, node["IsRepeating"]?.Number is > 0 );
		}

		public float At( float age )
		{
			float time = Length > 0 ? Math.Max( age - Delay, 0 ) / Length : 1;
			time = IsRepeating ? time % 1 : Math.Min( time, 1 );
			return From + Multiplier * (Curve?.At( time ) ?? Shape( time ));
		}

		/// <summary>Without a curve, it goes up until the start of the range and down after its end.</summary>
		float Shape( float time )
		{
			if ( time < FadeIn ) return time / FadeIn;
			return time > FadeOut && FadeOut < 1 ? (1 - time) / (1 - FadeOut) : 1;
		}
	}

	readonly List<(int Slot, string Path, Material Material)> _rented = [];
	WarframeMount _mount;
	Dictionary<string, float[]> _changes;
	GameObject _body;
	ModelRenderer _renderer;
	Fade[] _fades, _endFades;
	Vector3 _spin;
	float _age, _scale, _meshScale, _lifeSpan, _shownIntensity = 1;
	bool _isEnding, _isDone;

	public override bool IsDone => _isDone;

	internal override bool Setup( FxContext context, FxData data )
	{
		_mount = context.Mount;
		if ( data.Link( "Mesh" ) is not { } mesh || !_mount.ModelHeaders.Contains( mesh ) ) return false;
		var model = _models.Get( _mount, mesh, () => Model.Load( $"mount://{_mount.Ident}{mesh}.vmdl" ) );
		if ( model is null || model.IsError ) return false;

		_fades = data.List( "MaterialFade" ).Items.Select( Fade.Read ).ToArray();
		_endFades = data.List( "TriggeredMaterialFade" ).Items.Select( Fade.Read ).ToArray();
		_changes = data.MaterialParams();
		_lifeSpan = data.Number( "LifeSpan" );
		_meshScale = data.Number( "MeshScale", 1 );
		var (smallest, largest) = data.Range( "RandomMeshScale", 1, 1 );
		_scale = context.Scale * Game.Random.Float( smallest, largest );
		// Changing handedness turns it the other way.
		if ( data.Text( "TestRotateMode" ) == "TRM_AUTONOMOUS" ) _spin = -FxSpace.Direction( data.Numbers( "TestRotateSpeed" ) );

		_body = new GameObject( GameObject, true, "mesh" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden };
		_renderer = _body.AddComponent<ModelRenderer>();
		_renderer.Model = model;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		if ( !SetMaterials( model, data ) )
		{
			_body.Destroy();
			return false;
		}
		Apply();
		return true;
	}

	/// <returns>Whether any part of the mesh can be seen.</returns>
	bool SetMaterials( Model model, FxData data )
	{
		var (folder, overrides) = data.List( "OverrideMaterial" );
		var shown = new Material[model.Materials.Length];
		bool isVisible = false;
		for ( int i = 0; i < shown.Length; i++ )
		{
			var link = i < overrides.Count ? overrides[i].Value : null;
			bool isOverride = PropertyNode.IsSet( link );
			var own = model.Materials[i]?.Name ?? "";
			var path = isOverride ? PackagesBin.ResolvePath( folder, link ) : own.StartsWith( _mount.Ident + "/" ) ? own[_mount.Ident.Length..] : null;
			bool isAnimated = _fades.Concat( _endFades ).Any( x => !x.IsScale && (x.Slot < 0 || x.Slot == i) );
			var material = isAnimated ? FxMaterials.Rent( _mount, path, _changes ) : FxMaterials.Create( _mount, path, _changes );
			if ( isAnimated && material is not null ) _rented.Add( (i, path, material) );
			material ??= isOverride ? FxMaterials.Solid( _mount, path ) : FxMaterials.IsHidden( _mount, path ) ? null : model.Materials[i];
			isVisible |= material is not null;
			shown[i] = material ?? FxMaterials.Invisible;
		}
		// Only this one makes the engine draw the mesh after what is opaque. Nearly all of these meshes have one material.
		if ( shown.Length == 1 && shown[0] != model.Materials[0] ) _renderer.MaterialOverride = shown[0];
		else
			for ( int i = 0; i < shown.Length; i++ )
				if ( shown[i] != model.Materials[i] ) _renderer.Materials.SetOverride( i, shown[i] );
		return isVisible;
	}

	public override void Finish()
	{
		if ( _isEnding ) return;
		_isEnding = true;
		// One that ends by itself does not have to be stopped.
		if ( _endFades is not { Length: > 0 } && _fades is not null && _fades.Any( x => x.IsLast ) ) return;
		if ( _endFades is { Length: > 0 } ) _fades = _endFades;
		else _lifeSpan = FadeOutTime;
		_age = 0;
	}

	protected override void OnUpdate()
	{
		if ( !Active || _isDone || _renderer is null ) return;
		_age += Time.Delta;
		if ( _lifeSpan > 0 && _age >= _lifeSpan ) _isDone = true;
		foreach ( var fade in _fades )
			if ( fade.IsLast && _age >= fade.Delay + fade.Length ) _isDone = true;
		if ( _isEnding && _fades == _endFades && _fades.All( x => _age >= x.Delay + x.Length ) ) _isDone = true;
		if ( _isDone ) _body.Enabled = false;
		else Apply();
	}

	void Apply()
	{
		float size = _meshScale;
		foreach ( var fade in _fades )
		{
			float value = fade.At( _age );
			if ( fade.IsScale ) size = value;
			else
				foreach ( var (slot, _, material) in _rented )
					if ( fade.Slot < 0 || fade.Slot == slot ) FxMaterials.Animate( material, fade.Parameter, value );
		}
		// Nothing can be drawn without a size.
		_body.LocalScale = Math.Max( size * _scale, 0.0001f );
		if ( _spin != default ) _body.LocalRotation = Rotation.FromAxis( _spin.Normal, _spin.Length * _age );

		bool isFadingOut = _isEnding && _fades != _endFades && _lifeSpan == FadeOutTime;
		float shown = Intensity * (isFadingOut ? 1 - _age / FadeOutTime : 1);
		if ( shown == _shownIntensity ) return;
		_shownIntensity = shown;
		_renderer.Tint = Color.White.WithAlpha( shown.Clamp( 0, 1 ) );
	}

	protected override void OnDestroy()
	{
		// Ending may have changed values that the next one does not set.
		if ( !_isEnding )
			foreach ( var (_, path, material) in _rented ) FxMaterials.Return( _mount, path, _changes, material );
		_rented.Clear();
	}
}
