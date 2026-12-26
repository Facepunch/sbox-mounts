using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;

namespace ShadowsOfTheEmpire;

// A single local HUD slot per camera, regardless of weapon or number of walkers.
public sealed class BossHud : Component
{
	const string Alphabet = "0123456789%ATS-Boba FetlvDingEyGdrL";
	internal readonly record struct Glyph( Texture Image, int Advance, int X, int Y );
	Glyph[] glyphs;
	Component target;
	float until;
	bool hoth;
	internal int Percent { get; private set; }

	static PlayerController LocalDriver( GameObject source ) => !source.IsValid() ? null :
		source.GetComponentInParent<PlayerController>() ?? source.GetComponentInParent<BaseChair>()?.GetOccupant();

	internal static void Hit( Component boss, in DamageInfo hit )
	{
		var camera = boss.Scene.Camera;
		if ( !camera.IsValid() ) return;
		var driver = LocalDriver( hit.Attacker ) ?? LocalDriver( hit.Weapon );
		if ( !driver.IsValid() || driver.IsProxy ) return;
		var hud = camera.GetComponent<BossHud>() ?? camera.GameObject.AddComponent<BossHud>();
		hud.target = boss;
		hud.hoth = boss is HothWalker;
		hud.until = Time.Now + (hud.hoth ? 1 : 2);
	}

	// 428450 builds the ~o texture by stamping all eight neighbours,
	// tinting the outline RGB 50 in A1R5G5B5, then restoring the white face.
	internal static Glyph[] ReadFonts( Stream file, string letters = Alphabet, int digits = 11 )
	{
		var bank = new Glyph[letters.Length];
		Span<byte> metrics = stackalloc byte[16];
		var atlas = new byte[4096];
		for ( int i = 0; i < bank.Length; i++ )
		{
			int offset = (i < digits ? 0x4be680 : 0x4bd148) - 0x401a00;
			if ( i == 0 || i == digits )
			{
				file.Position = offset;
				file.ReadExactly( atlas );
			}
			file.Position = offset + 4096 + 4 + (letters[i]-32)*14;
			file.ReadExactly( metrics );
			int advance = Word( metrics, 2 ), dx = Word( metrics, 6 ), dy = Word( metrics, 4 );
			int x = Word( metrics, 8 ), y = Word( metrics, 10 ), w = Word( metrics, 12 ), h = Word( metrics, 14 );
			if ( letters[i] == ' ' )
			{
				bank[i] = new Glyph( null, advance, 0, 0 );
				continue;
			}
			if ( x < 0 || y < 0 || w <= 0 || h <= 0 || x+w > 64 || y+h > 128 || (digits > 0 && i < 15 ? advance != w+1 : advance <= 0) )
				throw new InvalidDataException( "Invalid PC boss font" );
			int stride = w+2;
			var pixels = new Color32[stride*(h+2)];
			for ( int row = 0; row < h; row++ )
			for ( int col = 0; col < w; col++ )
			{
				int p = (y+row)*64 + x+col;
				int ink = (atlas[p/2] >> (4-4*(p&1))) & 15;
				if ( ink == 0 ) continue;
				if ( ink != 15 ) throw new InvalidDataException( "Unexpected PC boss glyph" );
				int at = (row+1)*stride + col+1;
				for ( int j = -1; j <= 1; j++ )
				for ( int k = -1; k <= 1; k++ )
				{
					ref var pixel = ref pixels[at+j*stride+k];
					if ( pixel.a == 0 ) pixel = new Color32( 49,49,49,255 );
				}
				pixels[at] = new Color32( 255,255,255,255 );
			}
			var image = Texture.Create( stride, h+2, ImageFormat.RGBA8888 )
				.WithName( $"sote/boss/glyph{digits}_{i}" ).WithData( pixels ).Finish();
			bank[i] = new Glyph( image, advance, -dx, -dy );
		}
		return bank;
	}

	static int Word( ReadOnlySpan<byte> bytes, int at ) => BinaryPrimitives.ReadInt16LittleEndian( bytes[at..] );

	protected override void OnPreRender()
	{
		if ( target == null ) return;
		float left = until - Time.Now;
		if ( left <= 0 || !target.IsValid() || !target.Active || Scene.Camera?.GameObject != GameObject )
		{
			target = null;
			return;
		}
		if ( ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ) return;
		if ( glyphs == null )
		{
			if ( Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount mount ) return;
			using var stream = mount.OpenData( "Shadows.exe" );
			glyphs = ReadFonts( stream );
		}
		float ratio = target switch
		{
			HothWalker at => at.Health / VehicleCombat.AtAtHealth,
			GallBoss gall => gall.Health / 1000f,
			SuprosaLoader loader => loader.DisplayHealth / 1000f,
			PalaceGladiator gladiator => gladiator.DisplayHealth / 1000f,
			SewerPart eye => eye.Health / eye.MaxHealth,
			_ => ((EchoWalker)target).Health / 1000f
		};
		Percent = Math.Clamp( (int)(ratio * 100), ratio > 0 ? 1 : 0, 100 );
		int opacity = (int)(left * (hoth ? 255 : 127.5f));
		var color = new Color( 1,1,0, Math.Clamp( opacity, 0, 255 ) / 255f );
		using var painter = Scene.Camera.BeginHud();
		float scale = Screen.Size.y / 240f;
		Span<char> digits = stackalloc char[4];
		int first = 3, n = Percent;
		digits[3] = '%';
		do { digits[--first] = (char)('0'+n%10); n /= 10; } while ( n > 0 );
		for ( int line = 0; line < 2; line++ )
		{
			ReadOnlySpan<char> text = line == 1 ? digits[first..] : hoth ? "ATAT" :
				target is SuprosaLoader ? "Loader Droid" :
				target is PalaceGladiator ? "Gladiator" :
				target is SewerPart ? "Dianoga Eye" :
				target is GallBoss actor ? actor.Ship ? "Slave 1" : "Boba Fett" : "AT-ST";
			int width = 0;
			foreach ( char c in text ) width += glyphs[Alphabet.IndexOf( c )].Advance;
			float x = Screen.Size.x/2 - (width/2)*scale;
			int y = line == 1 ? 200 : hoth ? 186 : 190;
			foreach ( char c in text )
			{
				var g = glyphs[Alphabet.IndexOf( c )];
				if ( g.Image != null ) painter.Texture( g.Image, new Rect( x + g.X*scale, (y+g.Y)*scale, g.Image.Width*scale, g.Image.Height*scale ), color );
				x += g.Advance*scale;
			}
		}
	}

	protected override void OnDestroy()
	{
		target = null;
		glyphs = null;
	}
}
