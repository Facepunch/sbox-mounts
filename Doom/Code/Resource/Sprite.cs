using System;
using Doom.Wad;

namespace Doom;

/// <summary>
/// The shared frame every picture of a thing is drawn into. Doom places each sprite frame by its own
/// patch offsets, so frames of one animation differ in size and sit at different spots around the
/// thing's origin. A sprite renderer has one size and origin for every frame, so each frame is padded
/// into a canvas big enough for all of them, with the thing's origin at the same pixel in each.
/// Coordinates are pixels relative to the origin, x right and y down.
/// </summary>
public readonly record struct SpriteCanvas( int MinX, int MinY, int Width, int Height, int Lift = 0 )
{
	/// <summary>
	/// Where the thing's origin sits, as a fraction of the canvas (0,0 top left). <see cref="Lift"/>
	/// moves the origin that many pixels down the picture, which raises the sprite by as much.
	/// </summary>
	public Vector2 Origin => new( -MinX / (float)Width, (-MinY + Lift) / (float)Height );

	/// <summary>
	/// Raises the sprite so none of these frames reach below the origin. Many lumps hang a few pixels
	/// below it: vanilla never clipped sprites against the floor under them, but a depth buffer does,
	/// so source ports lift them onto the floor. Sprites drawn wholly above their origin (floating
	/// things) are left where they are.
	/// </summary>
	public SpriteCanvas OnFloor( IEnumerable<SpriteFrame> frames )
		=> this with { Lift = Math.Max( 0, frames.Max( f => f.Patch.Height - f.Patch.TopOffset ) ) };

	public static SpriteCanvas Around( IEnumerable<SpriteFrame> frames )
	{
		int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

		foreach ( var f in frames )
		{
			// A mirrored frame is flipped around the origin, so its left offset becomes its right.
			int left = f.Left;
			minX = Math.Min( minX, left );
			maxX = Math.Max( maxX, left + f.Patch.Width );
			minY = Math.Min( minY, -f.Patch.TopOffset );
			maxY = Math.Max( maxY, f.Patch.Height - f.Patch.TopOffset );
		}

		return new SpriteCanvas( minX, minY, Math.Max( 1, maxX - minX ), Math.Max( 1, maxY - minY ) );
	}
	internal Color32[] Pixels( SpriteFrame frame, Palette palette, bool fuzz )
	{
		var picture = frame.Patch.Picture;
		var pixels = new Color32[Width * Height];
		var noise = fuzz ? new Random( frame.Patch.Lump.Index ) : null;
		int x = frame.Left - MinX + (frame.Flipped ? picture.Width - 1 : 0);
		int y = -frame.Patch.TopOffset - MinY;
		int step = frame.Flipped ? -1 : 1;
		int source = 0;
		for ( int row = 0; row < picture.Height; row++ )
		{
			int target = (y + row) * Width + x;
			for ( int column = 0; column < picture.Width; column++, source++, target += step )
			{
				if ( picture.Opaque is not null && !picture.Opaque[source] ) continue;
				if ( noise is null )
				{
					var color = palette.Colors[picture.Pixels[source]];
					pixels[target] = new Color32( color.r, color.g, color.b );
				}
				else pixels[target] = new Color32( 0, 0, 0, noise.Next( 2 ) == 0 ? (byte)0 : (byte)96 );
			}
		}
		return pixels;
	}

}

/// <summary>One sprite frame drawn into its thing's <see cref="SpriteCanvas"/>, mirrored if the lump is used flipped.</summary>
public sealed class SpriteFrameTextureLoader( Palette palette, SpriteFrame frame, SpriteCanvas canvas, bool fuzz ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		return Texture.Create( canvas.Width, canvas.Height, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( canvas.Pixels( frame, palette, fuzz ) )
			.WithStaticUsage()
			.Finish();
	}
}

/// <summary>
/// A thing's animations as a sprite resource: its spawn animation, which plays by default, and
/// <see cref="DeathAnimation"/> if it can be killed. Every frame is a canvas texture, so one origin fits them all.
/// </summary>
public sealed class SpriteLoader( ThingType type, string[][] views, string[] death, SpriteCanvas canvas ) : ResourceLoader<GameMount>
{
	public const string DeathAnimation = "death";

	protected override object Load()
	{
		var sprite = new Sprite();
		sprite.Animations.Clear();
		for ( int i = 0; i < views.Length; i++ )
			sprite.Animations.Add( CreateAnimation( i == 0 ? type.Name : $"{type.Name}_{i + 1}", views[i], type.Tics, loop: true ) );

		if ( death is { Length: > 0 } && type.Death is { } d )
			sprite.Animations.Add( CreateAnimation( DeathAnimation, death, d.Tics, loop: d.Loop ) );

		if ( death is not null && Corpse.RaiseSequence( type.Id ) is { Frames: not null } raise && raise.Frames.All( type.Death.Frames.Contains ) )
		{
			var frames = raise.Frames.Select( c => death[type.Death.Frames.IndexOf( c )] ).ToArray();
			sprite.Animations.Add( CreateAnimation( "raise", frames, raise.Tics, loop: false ) );
		}
		return sprite;
	}

	private Sprite.Animation CreateAnimation( string name, string[] textures, int tics, bool loop ) => new()
	{
		Name = name,
		FrameRate = tics > 0 ? 35f / tics : 0f,
		LoopMode = loop && textures.Length > 1 ? Sprite.LoopMode.Loop : Sprite.LoopMode.None,
		Origin = canvas.Origin,
		Frames = textures.Select( t => new Sprite.Frame { Texture = Texture.Load( t, false ) } ).ToList(),
	};
}
