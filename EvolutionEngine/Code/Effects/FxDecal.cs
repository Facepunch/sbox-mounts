using System;
using System.Buffers.Binary;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>A picture on the surface in front of it, such as a bullet hole or a scorch. Its glow cools down first.</summary>
public sealed class FxDecal : FxElement
{
	/// <summary>For all marks together. The game also limits each kind.</summary>
	const int MostMarks = 150;
	const float ShortestFade = 0.25f;

	static readonly List<FxDecal> Marks = [];

	Decal _picture, _glow;
	FxDecalLook _look;
	float _age, _life = float.PositiveInfinity, _finished = float.PositiveInfinity;
	bool _isMark;

	public override bool IsDone => _age >= _life || _age >= _finished + ShortestFade;

	public override void Finish()
	{
		// Those with a life fade by themselves.
		if ( _life == float.PositiveInfinity ) _finished = MathF.Min( _finished, _age );
	}

	/// <summary>Puts a decal on a surface, where it stays when the effect that made it is over.</summary>
	/// <param name="place">Faces the surface.</param>
	/// <param name="parent">What the surface belongs to. Can be null.</param>
	internal static void Leave( Scene scene, FxContext context, FxData data, Transform place, GameObject parent = null, float life = float.PositiveInfinity, int maxCount = MostMarks )
	{
		if ( Application.IsDedicatedServer || context.Library.DecalOf( data ) is not { } look ) return;
		Marks.RemoveAll( x => !x.IsValid() );
		MakeRoom( maxCount, look );
		MakeRoom( MostMarks );

		using var push = scene.Push();
		var host = new GameObject( true, "decal" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden, WorldTransform = place.WithScale( 1 ) };
		if ( parent.IsValid() ) host.SetParent( parent, true );
		var decal = host.AddComponent<FxDecal>();
		decal._isMark = true;
		decal.Show( look, context.Scale, life );
		Marks.Add( decal );
	}

	/// <param name="look">Null for all marks.</param>
	static void MakeRoom( int most, FxDecalLook look = null )
	{
		int count = 0;
		FxDecal oldest = null;
		foreach ( var mark in Marks )
		{
			if ( look is not null && mark._look != look ) continue;
			oldest ??= mark;
			count++;
		}
		if ( count < Math.Max( most, 1 ) ) return;
		Marks.Remove( oldest );
		oldest.GameObject.Destroy();
	}

	internal override bool Setup( FxContext context, FxData data )
	{
		if ( context.Library.DecalOf( data ) is not { } look ) return false;
		Show( look, context.Scale, float.PositiveInfinity );
		return true;
	}

	void Show( FxDecalLook look, float scale, float life )
	{
		_look = look;
		_life = MathF.Min( life, look.Life );
		scale *= Game.Random.Float( look.Scale.Min, look.Scale.Max );
		float rotation = Game.Random.Float( 360 );
		int tile = Game.Random.Int( look.Pictures.Length - 1 );
		_picture = Add( look.Pictures[tile], 0 );
		_picture.ColorMix = look.ColorMix;
		if ( look.Glow is not null ) _glow = Add( look.Glow, 1 );
		Fade();

		Decal Add( DecalDefinition definition, uint layer )
		{
			var decal = AddComponent<Decal>();
			decal.Decals = [definition];
			decal.Scale = scale;
			decal.Rotation = rotation;
			decal.Depth = look.Depth * scale;
			decal.AttenuationAngle = 1;
			decal.SortLayer = layer;
			decal.Transient = _isMark;
			return decal;
		}
	}

	protected override void OnUpdate()
	{
		if ( !Active || _look is null ) return;
		_age += Time.Delta;
		if ( _isMark && (IsDone || !_picture.IsValid()) )
		{
			GameObject.Destroy();
			return;
		}
		Fade();
	}

	void Fade()
	{
		float level = Intensity * (1 - ((_age - _finished) / ShortestFade).Clamp( 0, 1 ));
		if ( _picture.IsValid() ) _picture.ColorTint = Color.White.WithAlpha( level * _look.Opacity.At( _age ) );
		if ( !_glow.IsValid() ) return;
		float glow = _look.GlowFade.At( _age );
		if ( glow > 0 || _age < _look.GlowFade.End ) _glow.ColorTint = (_look.GlowColor * (glow * level)).WithAlpha( 1 );
		else _glow.Destroy();
	}

	protected override void OnDestroy() => Marks.Remove( this );
}

/// <summary>How a value of a material changes over time.</summary>
/// <param name="From">Until when it rises, as a part of the length.</param>
/// <param name="To">From when it falls.</param>
internal sealed record FxDecalFade( float Delay, float Length, float From, float To, float Base, float Multiplier, FxCurve Curve )
{
	public static readonly FxDecalFade Always = new( 0, 0, 0, 1, 0, 1, null );

	public float End => Delay + Length;

	public static FxDecalFade Read( PropertyNode node )
	{
		var (from, to) = node["FadeRange"]?.Range ?? (0, 1);
		return new( node["Delay"]?.Number ?? 0, node["TimeLength"]?.Number ?? 0, from, to, node["BaseValue"]?.Number ?? 0, node["Multiplier"]?.Number ?? 1, FxCurve.Read( node["FadeCurve"] ) );
	}

	public float At( float age )
	{
		if ( Length <= 0 ) return Multiplier;
		float time = ((age - Delay) / Length).Clamp( 0, 1 );
		float level = Curve?.At( time ) ?? (time < From ? time / From : time > To ? (1 - time) / (1 - To) : 1);
		return Base + Multiplier * level;
	}
}

/// <summary>What a decal of the game looks like, for the decals of the engine. Sizes are in inches.</summary>
internal sealed class FxDecalLook
{
	/// <summary>The most pixels along a side of a picture that has to be converted.</summary>
	const int LargestPicture = 256;

	/// <summary>One of these is shown.</summary>
	public DecalDefinition[] Pictures { get; private init; }
	/// <summary>Null when it doesn't glow.</summary>
	public DecalDefinition Glow { get; private init; }
	public Color GlowColor { get; private init; }
	public FxDecalFade GlowFade { get; private init; }
	public FxDecalFade Opacity { get; private init; }
	public float ColorMix { get; private init; }
	public float Depth { get; private init; }
	public (float Min, float Max) Scale { get; private init; }
	public float Life { get; private init; }

	/// <summary>Returns null when it has no picture.</summary>
	public static FxDecalLook Read( WarframeMount mount, FxData data )
	{
		if ( data.Link( "Material" ) is not { } path || !mount.PackagesBin.Contains( path ) ) return null;
		var material = new MaterialData( mount.PackagesBin, path, OwnProperties( mount, path ) );
		int columns = Math.Max( (int)data.Number( "TilesNumberX", 1 ), 1 ), rows = Math.Max( (int)data.Number( "TilesNumberY", 1 ), 1 );
		float width = data.Number( "Width", 1 ) * ModelLoader.InchesPerMeter, height = data.Number( "Height", 1 ) * ModelLoader.InchesPerMeter;

		// Either the picture has the colour and the shape, or there is only a shape.
		Texture[] colors, normals = null;
		var tint = material.Vector( "PS:DiffuseColor" ) is { } color ? new Color( color.x, color.y, color.z ) : Color.White;
		if ( material.IsEnabled( "DIFFUSE_MAP" ) )
		{
			colors = Load( "DiffuseMap" ) is { } diffuse ? [diffuse] : null;
			columns = rows = 1;
		}
		else colors = Convert( "OpacityMap", ( x, _ ) => new Color32( 255, 255, 255, x ) );
		if ( colors is null ) return null;
		if ( material.IsEnabled( "NORMAL_MAP" ) || material["NORMALS"] == "NORMAL_MAP" ) normals = Convert( "NormalMap", ToNormal ) ?? (columns * rows == 1 && Load( "NormalMap" ) is { } normal ? [normal] : null);

		var fades = data.List( "MaterialFade" ).Items;
		var opacity = fades.FirstOrDefault( x => x["IsDissolve"]?.Number > 0 );
		var glowFade = fades.FirstOrDefault( x => x["Parameter"]?.Value == "EmissiveAttenuation" );
		// A script cools down the cracks of a slam.
		var script = data["ScriptInstance"];
		float brightness = material.Vector( "PS:EmissiveAttenuation" )?.x ?? material.Vector( "PS:EmissiveMapAtten" )?.x ?? 1;
		Texture glow = null;
		if ( material.IsEnabled( "EMISSIVE" ) || material.IsEnabled( "EMISSIVE_MAP" ) ) glow = Convert( "EmissiveMap", ( x, _ ) => new Color32( x, x, x, 255 ) )?[0] ?? Load( "EmissiveMap" );
		var glowColor = material.Vector( "PS:EmissiveColor" ) ?? material.Vector( "PS:EmissiveTintColor" ) ?? material.Vector( "PS:TintColor" ) ?? Vector4.One;

		float life = data.Number( "LifeSpan" );
		var ending = fades.FirstOrDefault( x => x["DestroyWhenComplete"]?.Number > 0 ) ?? opacity;
		if ( life <= 0 ) life = ending is not null ? FxDecalFade.Read( ending ).End : float.PositiveInfinity;

		return new()
		{
			Pictures = colors.Select( ( x, i ) => new DecalDefinition { ColorTexture = x, NormalTexture = normals?[i], Tint = tint, Width = width, Height = height } ).ToArray(),
			Glow = glow is null ? null : new DecalDefinition { ColorTexture = glow, BlendMode = Sandbox.Rendering.DecalBlendMode.Additive, Width = width, Height = height },
			GlowColor = new Color( glowColor.x, glowColor.y, glowColor.z ),
			GlowFade = glowFade is not null ? FxDecalFade.Read( glowFade )
				: script?["_fadeDuration"]?.Number is { } duration ? new( 0, duration, 0, 0, 0, script["_emissiveAtten"]?.Number ?? brightness, null )
				: FxDecalFade.Always with { Multiplier = brightness },
			Opacity = opacity is null ? FxDecalFade.Always : FxDecalFade.Read( opacity ),
			ColorMix = material.Vector( "PS:ColorOpacityMultiplier_NormalOpacityMultiplier_RoughnessOpacityMultiplier" )?.x ?? 1,
			Depth = data.Number( "Length", 1 ) * ModelLoader.InchesPerMeter,
			Scale = data.Range( "ScaleDeviation", 1, 1 ),
			Life = life
		};

		Texture Load( string slot ) => material.TexturePath( slot ) is { } texture && mount.TextureHeaders.Contains( texture ) ? mount.LoadTexture( texture ) : null;

		// Decals use all channels of a picture, but the game's shapes, and often its normals, have only one or two. Also cuts it in tiles.
		Texture[] Convert( string slot, Func<byte, byte, Color32> convert ) => material.TexturePath( slot ) is { } texture ? Tiles( mount, texture, columns, rows, convert ) : null;
	}

	static Color32 ToNormal( byte red, byte green )
	{
		float x = red / 127.5f - 1, y = green / 127.5f - 1;
		return new Color32( red, green, (byte)(127.5f + 127.5f * MathF.Sqrt( MathF.Max( 1 - x * x - y * y, 0 ) )), 255 );
	}

	/// <summary>Returns null when it is another kind of texture, which has all channels.</summary>
	static Texture[] Tiles( WarframeMount mount, string path, int columns, int rows, Func<byte, byte, Color32> convert )
	{
		if ( !mount.TextureHeaders.Contains( path ) ) return null;
		var body = mount.TextureBodies.Read( path );
		var full = mount.TextureDetails.Read( path );
		var data = new TextureData( mount.TextureHeaders.Read( path ), body.Length, full.Length );
		if ( data.Format is not (TextureFormat.Bc4 or TextureFormat.Bc5) ) return null;
		int level = 0;
		while ( level < data.Levels - 1 && Math.Max( (data.Width >> level) / columns, (data.Height >> level) / rows ) > LargestPicture ) level++;
		int width = Math.Max( data.Width >> level, 1 ), height = Math.Max( data.Height >> level, 1 );

		var source = data.Level( level, body, full );
		int channels = data.Format == TextureFormat.Bc5 ? 2 : 1, stride = (width + 3) / 4 * 4;
		var red = new byte[stride * ((height + 3) / 4 * 4)];
		var green = channels == 2 ? new byte[red.Length] : red;
		for ( int y = 0; y < height; y += 4 )
			for ( int x = 0; x < width; x += 4 )
			{
				ReadBlock( source, red, y * stride + x, stride );
				if ( channels == 2 ) ReadBlock( source[8..], green, y * stride + x, stride );
				source = source[(channels * 8)..];
			}

		var tiles = new Texture[columns * rows];
		int tileWidth = width / columns, tileHeight = height / rows;
		for ( int i = 0; i < tiles.Length; i++ )
		{
			var pixels = new byte[tileWidth * tileHeight * 4];
			int start = i / columns * tileHeight * stride + i % columns * tileWidth;
			for ( int y = 0; y < tileHeight; y++ )
				for ( int x = 0; x < tileWidth; x++ )
				{
					var color = convert( red[start + y * stride + x], green[start + y * stride + x] );
					var pixel = pixels.AsSpan( (y * tileWidth + x) * 4, 4 );
					(pixel[0], pixel[1], pixel[2], pixel[3]) = (color.r, color.g, color.b, color.a);
				}
			tiles[i] = Texture.Create( tileWidth, tileHeight ).WithData( pixels ).WithMips().Finish();
		}
		return tiles;
	}

	/// <summary>Reads one channel of 4 by 4 pixels.</summary>
	static void ReadBlock( ReadOnlySpan<byte> source, byte[] pixels, int start, int stride )
	{
		int first = source[0], last = source[1];
		ulong codes = BinaryPrimitives.ReadUInt64LittleEndian( source ) >> 16;
		for ( int i = 0; i < 16; i++, codes >>= 3 )
		{
			int code = (int)(codes & 7);
			pixels[start + (i >> 2) * stride + (i & 3)] = (byte)(code switch
			{
				0 => first,
				1 => last,
				_ when first > last => ((8 - code) * first + (code - 1) * last) / 7,
				6 => 0,
				7 => 255,
				_ => ((6 - code) * first + (code - 1) * last) / 5
			});
		}
	}

	static string OwnProperties( WarframeMount mount, string path )
	{
		var entry = mount.ModelHeaders.Read( path );
		if ( entry.Length == 0 ) return "";
		var reader = new AssetReader( entry );
		return AssetHeader.Read( ref reader ).Attributes;
	}
}
