using System.Runtime.CompilerServices;

namespace Source1.Bgt;

public sealed class InvisibilityPill : Pill
{
	protected override void Apply( GameObject target ) => Activate<Cloak>( target );
}

[Hide]
public sealed class Cloak : PillEffect
{
	const string CloakShader = "shaders/source1/vertexlitgeneric_cloak.shader";
	readonly Dictionary<ModelRenderer, Skin> _skins = new();
	readonly HashSet<ModelRenderer> _visible = new();
	readonly List<ModelRenderer> _retired = new();
	SoundHandle _loop;
	bool _playing;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		float remaining = Expires;
		if ( remaining <= 0 )
		{
			if ( _playing ) { Stop(); Play( "Stop" ); }
			return;
		}
		if ( !_playing )
		{
			_playing = true;
			_loop = Play( "Use" );
		}

		var player = GetComponent<PlayerController>();
		if ( player?.Renderer is not { IsValid: true } body ) return;
		var fade = System.MathF.Min( 30 - remaining, remaining );
		var warp = (player.Velocity.LengthSquared * 0.00001f).Clamp( 0, 1 );
		_visible.Clear();
		foreach ( var renderer in body.GetComponentsInChildren<ModelRenderer>() )
			Show( renderer, false, fade, warp );

		if ( GetComponent<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon { ViewModel: { IsValid: true } view } )
			foreach ( var renderer in view.GetComponentsInChildren<ModelRenderer>() )
				Show( renderer, true, fade / 5, warp );

		foreach ( var renderer in _skins.Keys )
			if ( !_visible.Contains( renderer ) ) _retired.Add( renderer );
		foreach ( var renderer in _retired )
			if ( _skins.Remove( renderer, out var skin ) ) skin.Restore();
		_retired.Clear();
	}

	void Show( ModelRenderer renderer, bool hands, float fade, float warp )
	{
		if ( !renderer.Model.IsValid() || !_visible.Add( renderer ) ) return;
		if ( !_skins.TryGetValue( renderer, out var skin ) || skin.Model != renderer.Model )
		{
			skin?.Restore();
			_skins[renderer] = skin = new Skin( renderer, hands );
		}
		skin.Update( new Vector2( fade.Clamp( 0, 0.8f ), warp ) );
	}

	// Mounted models select their authored invisible skin. Sandbox characters keep their own textures.
	sealed class Skin
	{
		static readonly ConditionalWeakTable<Material, Material> Materials = new();
		readonly ModelRenderer _renderer;
		readonly string _previousGroup, _cloakGroup;
		readonly Material _previousOverride, _cloakOverride;
		readonly List<(int Slot, Material Previous, Material Cloaked)> _slots = new();
		Vector2 _parameters = new( -1, 0 );
		public Model Model { get; }

		public Skin( ModelRenderer renderer, bool hands )
		{
			_renderer = renderer;
			Model = renderer.Model;
			_previousGroup = renderer.MaterialGroup ?? (Model.MaterialGroupCount > 0 ? Model.GetMaterialGroupName( 0 ) : null);
			for ( int i = 1; i < Model.MaterialGroupCount; i++ )
			{
				if ( !Model.GetMaterials( i ).Any( m => m?.ShaderName == CloakShader ) ) continue;
				_cloakGroup = Model.GetMaterialGroupName( i );
				renderer.MaterialGroup = _cloakGroup;
				return;
			}
			if ( hands ) return;
			_previousOverride = renderer.MaterialOverride;
			var materials = renderer.Materials;
			for ( int i = 0; i < materials.Count; i++ )
			{
				var previous = materials.GetOverride( i );
				var original = previous ?? _previousOverride ?? materials.GetOriginal( i );
				if ( !original.IsValid() ) continue;
				var cloak = Materials.GetValue( original, CreateCloak );
				_cloakOverride ??= cloak;
				_slots.Add( (i, previous, cloak) );
			}
			if ( _cloakOverride is null ) return;
			renderer.MaterialOverride = _cloakOverride;
			foreach ( var slot in _slots ) materials.SetOverride( slot.Slot, slot.Cloaked );
		}

		static Material CreateCloak( Material original )
		{
			var material = Material.Create( "Player cloak", CloakShader );
			material.SetFeature( "F_TRANSLUCENT", 1 );
			if ( original.GetTexture( "g_tColor" ) is { } color ) material.Set( "g_tColor", color );
			if ( original.GetTexture( "g_tNormal" ) is { } normal )
			{
				material.Set( "g_tNormal", normal );
				material.Set( "g_flSourceHasNormal", 1 );
			}
			return material;
		}

		public void Update( Vector2 parameters )
		{
			if ( _parameters == parameters || (_cloakGroup is null && _cloakOverride is null) ) return;
			_parameters = parameters;
			_renderer.Attributes.Set( "SourceEntityCloak", parameters );
		}

		public void Restore()
		{
			if ( !_renderer.IsValid() || (_cloakGroup is null && _cloakOverride is null) ) return;
			_renderer.Attributes.Set( "SourceEntityCloak", new Vector2( -1, 0 ) );
			if ( _cloakGroup is not null && _renderer.MaterialGroup == _cloakGroup )
				_renderer.MaterialGroup = _previousGroup;
			if ( _cloakOverride is not null && _renderer.MaterialOverride == _cloakOverride )
				_renderer.MaterialOverride = _previousOverride;
			foreach ( var slot in _slots )
				if ( _renderer.Materials.GetOverride( slot.Slot ) == slot.Cloaked )
					_renderer.Materials.SetOverride( slot.Slot, slot.Previous );
		}
	}

	SoundHandle Play( string suffix ) => Sounds.Sound( $"Aid_Invisability.{suffix}", "bgt" ) is { } sound
		? GameObject.PlaySound( sound ) : null;

	protected override void OnDisabled() => Stop();

	void Stop()
	{
		foreach ( var skin in _skins.Values ) skin.Restore();
		_skins.Clear();
		_loop?.Stop();
		_loop = null;
		_playing = false;
	}
}
