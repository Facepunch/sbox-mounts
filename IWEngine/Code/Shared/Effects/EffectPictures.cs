namespace IWEngine;

/// <summary>What a kind of particle is drawn with. The material is missing until it has been read.</summary>
sealed class EffectPicture
{
	public Material Material { get; private set; }
	public Texture Texture { get; private set; }
	DecalDefinition _stain;
	/// <summary>It as something to put on a surface, which the engine doesn't draw without one of these.</summary>
	public List<DecalDefinition> Stain => Texture is null ? null : [_stain ??= new() { ColorTexture = Texture, Width = 1, Height = 1 }];
	/// <summary>It adds light instead of covering what's behind it.</summary>
	public bool Glows { get; init; }
	/// <summary>It's smoke, dust or fog.</summary>
	public bool IsHaze { get; init; }
	/// <summary>How many pictures it has next to and below each other.</summary>
	public int Columns { get; init; } = 1;
	public int Rows { get; init; } = 1;

	public void Fill( string name, Texture texture )
	{
		if ( texture is null ) return;
		Texture = texture;
		var material = Material.Create( name, "shaders/line.shader", false );
		material.Set( "g_tColor", texture );
		Material = material;
	}
}

/// <summary>The pictures and models that a game's effects are made of, read when they are first needed.</summary>
abstract class EffectPictures( IWMount game )
{
	readonly Dictionary<string, EffectPicture> _pictures = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Model> _models = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _prepared = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>At the end of a name for what adds light, in games where the picture itself doesn't say so.</summary>
	public const string Glow = "#glow";

	/// <summary>How much brighter than a color lights are.</summary>
	public abstract float LightPower { get; }
	/// <summary>How thick smoke is, next to what the game says.</summary>
	public virtual float HazeShare => 1;

	/// <summary>What something is drawn with by its name, or null. It's still empty the first time.</summary>
	public EffectPicture Get( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( _pictures.TryGetValue( name, out var picture ) ) return picture;
		return _pictures[name] = Make( name );
	}

	/// <summary>Begin to read it.</summary>
	protected abstract EffectPicture Make( string name );
	/// <summary>Everything that an effect needs.</summary>
	protected abstract (IEnumerable<string> Pictures, IEnumerable<string> Models, IEnumerable<string> Effects) PartsOf( string effect );
	/// <summary>The game's name for a model by the one that effects use, or null for those that aren't to be seen.</summary>
	protected virtual string ModelOf( string name ) => name;

	/// <summary>A model that flies around, or null while it isn't there yet.</summary>
	public Model GetModel( string name )
	{
		if ( (name = ModelOf( name )) is null ) return null;
		if ( _models.TryGetValue( name, out var model ) ) return model;
		_models[name] = null;
		if ( game.FindModel( name ) is { } path ) _ = LoadModel( name, path );
		return null;
	}

	async Task LoadModel( string name, string path )
	{
		if ( await PreparedModel.LoadAsync( path ) is { IsValid: true, IsError: false } model ) _models[name] = model;
	}

	/// <summary>Read everything an effect needs, so that it's there the first time.</summary>
	public void Prepare( string name )
	{
		if ( name is null || !_prepared.Add( name ) ) return;
		var (pictures, models, effects) = PartsOf( name );
		foreach ( var picture in pictures ) Get( picture );
		foreach ( var model in models ) GetModel( model );
		foreach ( var other in effects ) Prepare( other );
	}
}
