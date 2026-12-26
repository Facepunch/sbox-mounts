using System;
using System.Collections.Generic;
using Sandbox;
using static Sandbox.Rendering.FilterMode;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	[ConVar( "bstone_inventory_hud", ConVarFlags.Saved )] public static bool InventoryHud { get; set; } = true;
	[ConVar( "bstone_hud_feedback", ConVarFlags.Saved )] public static bool HudFeedback { get; set; } = true;
	[ConVar( "bstone_inventory_offset_x", ConVarFlags.Saved )] public static int OffsetX { get; set; }
	[ConVar( "bstone_inventory_offset_y", ConVarFlags.Saved )] public static int OffsetY { get; set; }

	int localTokens;
	Companion companion;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ReceiveTokens( int tokens ) => localTokens = tokens;

	void DrawCompanion()
	{
		if ( Sandbox.Mounting.Directory.Get( "bstone" ) is not BlakeStoneMount { Font: { }, Pictures: { } } mount ) return;
		PlayerController local = null;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( !p.IsProxy ) { local = p; break; }
		if ( !local.IsValid() ) return;
		bool full = local.GetComponent<BaseInventoryComponent>()?.ActiveItem is BlakeGun gun && gun.IsHeld;
		bool covered = full && texture == null && (hurtPlayer != local || Time.Now >= attackedAt + Attacker.Duration);
		companion ??= new Companion();
		companion.Sample( Cards, localTokens, full, covered );
		companion.Draw( Scene.Camera, mount, full, covered, full ? null : texture );
	}

	sealed class Companion : IDisposable
	{
		// The companion uses blue before green. The map and full bar use green before blue.
		static ReadOnlySpan<int> Bits => [1, 2, 8, 4, 16];
		static ReadOnlySpan<int> Pages => [33, 34, 36, 35, 37];
		readonly Texture[] icons = new Texture[5], lines = new Texture[3];
		readonly List<Notice> notices = new( 2 );
		readonly record struct Notice( bool Card, string Text, float Start );
		Texture label;
		int cards = -1, tokens, lineCount;
		float next, wrapWidth;
		bool dirty;

		public void Dispose()
		{
			label?.Dispose();
			foreach ( var icon in icons ) icon?.Dispose();
			ReleaseLines();
		}

		void ReleaseLines()
		{
			while ( lineCount > 0 )
			{
				lines[--lineCount].Dispose();
				lines[lineCount] = null;
			}
		}

		void Add( bool card, string text )
		{
			dirty = true;
			var n = new Notice( card, text, Time.Now );
			for ( int i = 0; i < notices.Count; i++ )
				if ( notices[i].Card == card ) { notices[i] = n; return; }
			notices.Add( n );
		}

		internal void Sample( int mask, int count, bool full, bool covered )
		{
			if ( Time.Now >= next )
			{
				next = Time.Now + .15f;
				if ( cards >= 0 && HudFeedback )
				{
					if ( !full )
						for ( int i = 0; i < 5; i++ )
						{
							if ( (mask & ~cards & Bits[i]) == 0 ) continue;
							string name = i switch { 0 => "RED", 1 => "YELLOW", 2 => "BLUE", 3 => "GREEN", _ => "GOLD" };
							Add( true, name + " ACCESS CARD ACQUIRED" );
						}
					if ( !covered && count > tokens ) Add( false, $"TOKENS +{count - tokens}" );
				}
				cards = mask;
				tokens = count;
			}
			for ( int i = notices.Count - 1; i >= 0; i-- )
				if ( Time.Now >= notices[i].Start + 3 ) { notices.RemoveAt( i ); dirty = true; }
			if ( notices.Count == 0 && lineCount > 0 ) ReleaseLines();
		}

		static Texture Crop( VSwap pictures, int page )
		{
			Span<byte> data = stackalloc byte[64 * 64 * 4];
			pictures.WriteRgba( pictures.SpriteStart + page, data );
			var (l, r, t, b) = ItemPrefab.Bounds( data );
			int width = r - l + 1, height = b - t + 1;
			for ( int y = 0; y < height; y++ )
				data.Slice( ((y + t) * 64 + l) * 4, width * 4 ).CopyTo( data[(y * width * 4)..] );
			return Texture.Create( width, height ).WithData( data[..(width * height * 4)].ToArray() ).Finish();
		}

		static int Measure( InfoFont font, string text )
		{
			int width = 0;
			foreach ( var ch in text ) width += font.Width( ch );
			return width;
		}

		static Texture Render( InfoFont font, string text )
		{
			int width = Measure( font, text ), x = 0;
			var pixels = new byte[width * font.Height * 4];
			foreach ( var c in text )
			{
				int w = font.Width( c );
				var glyph = font.Glyph( c );
				for ( int i = 0; i < glyph.Length; i++ )
					if ( glyph[i] != 0 ) pixels.AsSpan( (x + i % w + i / w * width) * 4, 4 ).Fill( 255 );
				x += w;
			}
			return Texture.Create( width, font.Height ).WithData( pixels ).Finish();
		}

		int previousMask;
		void Wrap( InfoFont font, float width, int mask )
		{
			if ( !dirty && wrapWidth == width && previousMask == mask ) return;
			dirty = false;
			wrapWidth = width;
			previousMask = mask;
			ReleaseLines();
			if ( mask == 0 ) return;
			var rows = new List<string>( 4 );
			for ( int i = 0; i < notices.Count; i++ )
			{
				if ( (mask & 1 << i) == 0 ) continue;
				string line = "";
				foreach ( var word in notices[i].Text.Split( ' ' ) )
				{
					if ( line.Length > 0 && Measure( font, line + " " + word ) > width )
					{
						rows.Add( line );
						line = "";
					}
					if ( Measure( font, word ) > width )
					{
						foreach ( char ch in word )
						{
							if ( line.Length > 0 && Measure( font, line + ch ) > width ) { rows.Add( line ); line = ""; }
							line += ch;
						}
					}
					else line = line.Length == 0 ? word : line + " " + word;
				}
				if ( line.Length > 0 ) rows.Add( line );
			}
			for ( int i = Math.Max( 0, rows.Count - 3 ); i < rows.Count; i++ )
				lines[lineCount++] = Render( font, rows[i] );
		}

		static void Text( Painter painter, Texture text, float x, float y, float scale, Color color, float alpha )
		{
			float w = text.Width * scale, h = text.Height * scale;
			painter.Texture( text, new Rect( x + 1, y + 1, w, h ), Color.Black.WithAlpha( 190 / 255f * alpha ), Point );
			painter.Texture( text, new Rect( x, y, w, h ), color.WithAlpha( alpha ), Point );
		}

		static void Back( Painter painter, HudBox r, float alpha )
		{
			Color back = new Color32( 25, 29, 27, 158 );
			painter.Texture( Texture.White, new Rect( r.X, r.Y, r.W, r.H ), back.WithAlpha( back.a * alpha ), Point );
		}

		internal void Draw( CameraComponent camera, BlakeStoneMount mount, bool full, bool covered, Texture message )
		{
			int mask = 0;
			float alpha = 1;
			if ( HudFeedback )
				for ( int i = 0; i < notices.Count; i++ )
				{
					var n = notices[i];
					if ( !(n.Card ? full : covered) ) mask |= 1 << i;
					float age = Time.Now - n.Start;
					alpha = Math.Min( alpha, Math.Min( age / .15f, (3 - age) / .25f ) );
				}
			bool keys = InventoryHud && !full && cards > 0;
			if ( !keys && mask == 0 && message == null ) return;
			float u = Screen.Height / 480f, size = 2 * u, width = 0;
			Wrap( mount.Font, (Math.Min( 240 * u, Screen.Width - 32 ) - 20 * u) / size, mask );
			if ( keys )
			{
				label ??= Render( mount.Font, "KEYS" );
				width = 28 * u + label.Width * size;
				for ( int i = 0; i < 5; i++ )
				{
					if ( (cards & Bits[i]) == 0 ) continue;
					var icon = icons[i] ??= Crop( mount.Pictures, Pages[i] );
					width += Math.Min( 27 * u, 12 * u * icon.Width / icon.Height ) + 4 * u;
				}
			}
			float step = mount.Font.Height * size + 4 * u;
			var layout = CompanionLayout.Place( Screen.Width, Screen.Height, width, lineCount > 0 ? lineCount * step + 12 * u : 0,
				message != null, OffsetX, OffsetY );
			using var p = camera.BeginHud();
			if ( layout.Keys is { W: > 0 } k )
			{
				Back( p, k, 1 );
				float x = k.X + 10 * u;
				Text( p, label, x, k.Y + (k.H - label.Height * size) / 2, size, new Color32( 244, 210, 76 ), 1 );
				x += label.Width * size + 8 * u;
				for ( int i = 0; i < 5; i++ )
				{
					if ( (cards & Bits[i]) == 0 ) continue;
					var icon = icons[i];
					float scale = Math.Min( 27 * u / icon.Width, 12 * u / icon.Height );
					float w = icon.Width * scale, h = icon.Height * scale;
					p.Texture( icon, new Rect( x, k.Y + (k.H - h) / 2, w, h ), Color.White, Point );
					x += w + 4 * u;
				}
			}
			if ( layout.Feedback is { W: > 0 } f )
			{
				Back( p, f, alpha );
				for ( int i = 0; i < lineCount; i++ )
					Text( p, lines[i], f.X + 10 * u, f.Y + 6 * u + i * step, size, new Color32( 238, 228, 201 ), alpha );
			}
			if ( layout.Message is { W: > 0 } m )
				p.Texture( message, new Rect( m.X, m.Y, m.W, m.H ), Color.White, Point );
		}
	}
}
