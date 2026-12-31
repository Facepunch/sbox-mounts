using System.Text.RegularExpressions;
using CallOfDuty.Formats;

namespace CallOfDuty;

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
	readonly Dictionary<(string, bool), EffectPicture> _pictures = [];
	readonly Dictionary<string, Model> _models = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _prepared = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The game's settings for some of these are in a file that didn't come with it.</summary>
	static string[] FilesOf( string name ) => [name, Regex.Replace( name, @"/sn/(\w+?)_?sn_?(stage)?(\d)$", "/$1_stage$3" ), Regex.Replace( name, "(_sn|_alph)$", "" ), Regex.Replace( name, "_m$", "a" ), "gfx/effects/fire/fire_wisp1"];

	public EffectPicture Get( string name, bool glows )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( _pictures.TryGetValue( (name, glows), out var picture ) ) return picture;
		picture = _pictures[(name, glows)] = new() { Glows = glows };
		_ = Load( name, picture );
		return picture;
	}

	async Task Load( string name, EffectPicture picture )
	{
		Pixels? pixels = null;
		byte[] data = null;
		await GameTask.RunInThreadAsync( () =>
		{
			pixels = FilesOf( name ).Select( host.ReadPicture ).FirstOrDefault( x => x is not null );
			if ( pixels is not { } read ) return;
			data = TextureDecoder.ToRgba( read );
			if ( !picture.Glows ) return;
			// What adds light doesn't care for this
			for ( int i = 3; i < data.Length; i += 4 ) data[i] = 255;
		} );
		await GameTask.MainThread();
		if ( pixels is not { } found || !host.IsMounted ) return;
		var key = $"cod_{name}{(picture.Glows ? "_glow" : "")}";
		picture.Texture = Texture.Create( found.Width, found.Height ).WithName( key ).WithData<byte>( data ).WithMips().Finish();
		var material = Material.Create( key, "shaders/line.shader", false );
		material.Set( "g_tColor", picture.Texture );
		picture.Material = material;
	}

	/// <summary>A model that flies around, or null while it isn't there yet.</summary>
	public Model GetModel( string name )
	{
		if ( name.StartsWith( "xmodel/", StringComparison.OrdinalIgnoreCase ) ) name = name["xmodel/".Length..];
		if ( _models.TryGetValue( name, out var model ) ) return model;
		_models[name] = null;
		if ( host.FindModel( name ) is { } path ) _ = LoadModel( name, path );
		return null;
	}

	async Task LoadModel( string name, string path )
	{
		if ( await PreparedModel.LoadAsync( path ) is { IsValid: true, IsError: false } model ) _models[name] = model;
	}

	/// <summary>Read everything an effect needs, so that it's there the first time.</summary>
	public void Prepare( string name )
	{
		if ( name is null || !_prepared.Add( name ) || host.ReadEffect( name ) is not { } effect ) return;
		foreach ( var part in effect )
		{
			var shape = EffectParticle.ShapeOf( part );
			foreach ( var picture in part.Pictures ) Get( picture, !part.Flags.Contains( "useAlpha" ) && shape != EffectShape.Mark );
			foreach ( var model in part.Models ) GetModel( model );
			foreach ( var other in part.Plays.Concat( part.Trails ).Concat( part.Impacts ).Concat( part.Ends ) ) Prepare( other );
		}
	}
}
