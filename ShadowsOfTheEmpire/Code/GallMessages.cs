using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ShadowsOfTheEmpire;

// Gall's six Jedi communicator entries. Text stays in the installed PC executable.
public sealed class GallMessages : Component
{
	const string Letters = " !',.1ABFGILSTWabcdefghijklmnoprstuvwy";
	BossHud.Glyph[] font;
	string text;
	[Property] public EchoEncounter Encounter { get; set; }
	SoundHandle voice;

	internal void Play( int slot )
	{
		if ( Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount mount ) return;
		using var file = mount.OpenData( "Shadows.exe" );
		// 44E7A0 loads the paired text and speech indices. Steam PE sections
		// use different raw offsets for the pointer table and the string.
		int Word( int address )
		{
			Span<byte> bytes = stackalloc byte[4];
			file.Position = address - 0x401c00;
			file.ReadExactly( bytes );
			return BinaryPrimitives.ReadInt32LittleEndian( bytes );
		}
		int line = Word( 0x6f08d8 + 4 * slot );
		int take = Word( 0x6f0950 + 4 * slot );
		if ( take is < 12 or > 17 || line is < 0x4c6000 or > 0x4c8000 ) return;
		file.Position = line - 0x401a00;
		Span<byte> raw = stackalloc byte[256];
		file.ReadExactly( raw );
		int end = raw.IndexOf( (byte)0 );
		if ( end < 0 ) return;
		font ??= BossHud.ReadFonts( file, Letters, 0 );
		text = Encoding.ASCII.GetString( raw[..end] ).Replace( "~o", "" ).Replace( "~h", "" ).Replace( "~n", "\n" );
		voice?.Stop();
		int id = take == 17 ? 21 : take + 2;
		var sound = SoundFile.Load( $"mount://sote/sounds/ilb{id}.vsnd" );
		if ( sound != null && sound.IsValid ) voice = Sound.Play( new SoundEvent { Sounds = [sound], UI = true } );
	}

	protected override void OnPreRender()
	{
		if ( text == null || !Encounter.IsValid() || Encounter.MessageSeconds <= 0 || !Scene.Camera.IsValid() ||
			ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ) return;
		using var painter = Scene.Camera.BeginHud();
		// 47999B sets (75,75), 47A05F advances past the communicator graphic.
		float scale = Screen.Size.y / 240f;
		int x = 125, y = 75;
		foreach ( char c in text )
		{
			if ( c == '\n' ) { x = 125; y += 12; continue; }
			int index = Letters.IndexOf( c );
			if ( index < 0 ) continue;
			var g = font[index];
			if ( g.Image != null ) painter.Texture( g.Image, new Rect( (x + g.X)*scale, (y + g.Y)*scale,
				g.Image.Width*scale, g.Image.Height*scale ), new Color( .5f, 1, .5f ) );
			x += g.Advance;
		}
	}

	protected override void OnDestroy()
	{
		voice?.Stop();
		font = null;
	}
}
