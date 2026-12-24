using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>What a kind of particle is drawn with. The material is missing until it has been read.</summary>
sealed class EffectPicture
{
	public Material Material;
	public Texture Texture;
	DecalDefinition _stain;
	/// <summary>It as something to put on a surface, which the engine doesn't draw without one of these.</summary>
	public List<DecalDefinition> Stain => Texture is null ? null : [_stain ??= new() { ColorTexture = Texture, Width = 1, Height = 1 }];
	/// <summary>It adds light instead of covering what's behind it.</summary>
	public bool Glows;
}

/// <summary>The pictures and models that effects are made of, read when they are first needed.</summary>
sealed class EffectPictures( GameMount host )
{
	readonly Dictionary<string, EffectPicture> _pictures = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Model> _models = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _prepared = new( StringComparer.OrdinalIgnoreCase );

	public EffectPicture Get( ZoneMaterial source )
	{
		source = host.Resolve( source );
		if ( source is null ) return null;
		if ( _pictures.TryGetValue( source.Name, out var picture ) ) return picture;
		// Low bits of the state word: source and destination blend. Those that bend the view aren't pictures.
		picture = _pictures[source.Name] = new() { Glows = (source.StateBits >> 4 & 15) == 2 };
		if ( !source.TechniqueSet.TrimStart( ',' ).StartsWith( "distortion" ) ) _ = Load( source, picture );
		return picture;
	}

	async Task Load( ZoneMaterial source, EffectPicture picture )
	{
		if ( await host.Materials.LoadImageAsync( source, $"bo2_{source.Name}" ) is not { } texture ) return;
		picture.Texture = texture;
		var material = Material.Create( $"bo2_{source.Name}", "shaders/line.shader", false );
		material.Set( "g_tColor", texture );
		picture.Material = material;
	}

	/// <summary>A model that flies around, or null while it isn't there yet.</summary>
	public Model GetModel( string name )
	{
		// Some are only a box to put a stain in, or a stand-in for something that's missing
		if ( name.StartsWith( "fx_decal" ) || name.StartsWith( "fx_axis" ) ) return null;
		if ( _models.TryGetValue( name, out var model ) ) return model;
		_models[name] = null;
		if ( host.FindModel( name ) is { } path ) _ = LoadModel( name, path );
		return null;
	}

	async Task LoadModel( string name, string path )
	{
		if ( await ModelLoader.LoadPreparedAsync( path ) is { IsValid: true, IsError: false } model ) _models[name] = model;
	}

	EffectPicture _blood;
	bool _bloodAsked;

	/// <summary>The stain that hits leave on bodies, or null while it isn't there yet.</summary>
	public EffectPicture Blood
	{
		get
		{
			if ( !_bloodAsked ) _ = LoadBlood();
			return _blood is { Texture: not null } ? _blood : null;
		}
	}

	async Task LoadBlood()
	{
		_bloodAsked = true;
		if ( host.GetByPath( host.FindModel( "fx_decal_character_blood" ) ) is not ModelLoader box ) return;
		ZoneMaterial paint = null;
		await GameTask.RunInThreadAsync( () => paint = box.Read()?.Pieces.FirstOrDefault()?.Material );
		await GameTask.MainThread();
		_blood = Get( paint );
	}

	/// <summary>Read everything an effect needs, so that it's there the first time.</summary>
	public void Prepare( string name )
	{
		if ( name is null || !_prepared.Add( name ) || host.FindEffect( name ) is not { } effect ) return;
		foreach ( var element in effect.Elements )
		{
			foreach ( var material in element.Materials ) Get( material );
			if ( element.Shape == EffectShape.Model )
				foreach ( var model in element.Names ) GetModel( model );
			if ( element.Shape == EffectShape.Runner )
				foreach ( var other in element.Names ) Prepare( other );
			foreach ( var other in new[] { element.OnImpact, element.OnDeath, element.Emitted, element.Attached } ) Prepare( other );
		}
	}
}
