using Sandbox;
using System;
using static Sandbox.Rendering.FilterMode;

namespace BlakeStone;

public sealed partial class BlakeWorld : Component.IDamageable.IEvents
{
	PlayerController hurtPlayer;
	Attacker attacker;
	double attackedAt;

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || !e.Victim.GetComponent<PlayerController>( true ).IsValid() ) return;
		var owner = e.Victim.Network.Owner ?? Connection.Local;
		if ( owner != null && players.TryGetValue( owner, out var kit ) )
			kit.EndLife( Networking.IsActive && Networking.MaxPlayers > 1 );
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.Victim.GetComponent<PlayerController>() is not { } p ||
			!e.DamageInfo.Attacker.IsValid() || e.DamageInfo.Attacker.GetComponent<BlakeActor>() is not { } npc ||
			npc.World != this || ActorData.Portrait( npc.Kind ).Name == null ) return;
		var owner = p.Network.Owner ?? Connection.Local;
		if ( owner == null ) return;
		using ( Rpc.FilterInclude( owner ) ) Attacked( p, npc.Kind, Time.Now );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Attacked( PlayerController player, string kind, float at )
	{
		hurtPlayer = player;
		attackedAt = at;
		attacker = ActorData.Portrait( kind );
	}

	[ConVar( "bstone_hud_size", ConVarFlags.Saved )] public static int HudSize { get; set; } = 75;
	Bar status;
	int messageSerial;

	internal float DrawStatus( Painter painter, BlakeGun gun )
	{
		var mount = Sandbox.Mounting.Directory.Get( "bstone" ) as BlakeStoneMount;
		if ( mount?.Status == null || !gun.Owner.IsValid() || gun.Owner.GetComponentInParent<IDamageable>() is not { } vitals ) return 0;
		status ??= new Bar();
		float scale = Screen.Width / 320f * (HudSize is 50 or 60 or 75 or 85 or 100 ? HudSize : 75) / 100f;
		bool same = hurtPlayer.IsValid() && gun.Owner == hurtPlayer;
		int message = info.Visible( Time.Now, same ? attackedAt : 0 ) ? messageSerial :
			same && Time.Now < attackedAt + Attacker.Duration ? -attacker.Frame( Time.Now ) : 0;
		status.Paint( painter, mount, gun, this, scale, Math.Max( 0, (int)vitals.Health ), message );
		return MathF.Floor( 48 * scale );
	}

	sealed class Bar : IDisposable
	{
		readonly Monitor monitor = new();
		readonly InfoArea idle = new();
		readonly byte[] strip = new byte[320 * 16 * 4], bar = new byte[320 * 48 * 4], panel = new byte[109 * 37 * 4];
		Texture top, bottom;
		int lives = -1, tokens = -1, serial = -1;
		readonly record struct Fields( int Hp, int Charge, int Rank, int Heart, int Score, int Cards, bool Ready, bool Roll, int Wave );
		Fields previous;
		public void Dispose()
		{
			top?.Dispose();
			bottom?.Dispose();
		}

		static void Upload( ref Texture texture, byte[] data, int height )
		{
			if ( texture == null ) texture = Texture.Create( 320, height ).WithData( data ).Finish();
			else texture.Update( data );
		}

		internal void Paint( Painter painter, BlakeStoneMount mount, BlakeGun gun, BlakeWorld world, float scale, int hp, int message )
		{
			var pics = mount.Status.Pages;
			var font = mount.Font;
			var palette = mount.Pictures;
			void Pic( byte[] buffer, int index, int x, int y )
			{
				var pic = pics[index];
				for ( int i = 0; i < pic.Height; i++ )
					for ( int j = 0; j < pic.Width; j++ )
						palette.WriteColor( pic.Pixels[i * pic.Width + j], buffer.AsSpan( ((y + i) * 320 + x + j) * 4 ) );
			}
			void Text( byte[] buffer, ReadOnlySpan<char> text, int x, int y, int color )
			{
				foreach ( var c in text )
				{
					var glyph = font.Glyph( c );
					int width = font.Width( c );
					for ( int i = 0; i < glyph.Length; i++ )
						if ( glyph[i] != 0 ) Dot( buffer, x + i % width, y + i / width, color );
					x += width;
				}
			}
			if ( lives != gun.Lives )
			{
				lives = gun.Lives;
				Pic( strip, 49, 0, 0 );
				int floor = world.MapSlot % 15;
				string label = floor is 0 or >= 10 ? "SECRET " + (floor == 0 ? 1 : floor - 8) : "FLOOR: " + floor;
				string life = "LIVES: " + lives;
				Text( strip, label, 18, 6, 0x1c1c1c );
				Text( strip, label, 17, 5, 0xffffff );
				Text( strip, life, 268, 6, 0x1c1c1c );
				Text( strip, life, 267, 5, 0xffffff );
				Upload( ref top, strip, 16 );
			}
			monitor.Update( Time.Delta, hp, gun.Points );
			int wave = 0;
			foreach ( int n in monitor.Segments ) wave = (wave << 5) | n;
			var current = new Fields( hp, gun.Charge, gun.Rank, monitor.Heart, monitor.Score, world.Cards, Time.Now >= gun.Ready,
				monitor.Score > 9999999 && ((int)(Time.Now * 2) & 1) == 0, wave );
			bool update = message != serial || world.localTokens != tokens;
			if ( update && message >= 0 )
			{
				tokens = world.localTokens;
				if ( message == 0 ) idle.Receive( $"\r    NO MESSAGES.^FCA8\r    FOOD TOKENS: {tokens}^XX", 0, Time.Now, font );
				(message == 0 ? idle : world.info).Draw( font, palette, panel, 255 );
			}
			if ( current != previous || update )
			{
				serial = message;
				previous = current;
				Pic( bar, 50, 0, 0 );
				for ( int i = 0; i < 6; i++ ) Pic( bar, 21 + monitor.Segments[i], 120 + i * 8, 8 );
				Pic( bar, 18 + monitor.Heart, 120, 32 );
				Span<char> digits = stackalloc char[16];
				hp.TryFormat( digits, out int len );
				int pad = Math.Max( 0, 3 - len );
				digits[..len].CopyTo( digits[pad..] );
				digits[..pad].Fill( ' ' );
				digits[pad + len] = '%';
				Text( bar, digits[..(pad + len + 1)], 149, 34, 0x9a9ae7 );
				if ( gun.Rank == 0 ) Pic( bar, current.Ready ? 6 : 5, 232, 0 );
				else
				{
					int unlit = 21 - (gun.Charge * 21 + 50) / 100;
					var (dim, lit) = unlit <= 6 ? (0x005d00, 0x00a600) : unlit <= 13 ? (0x656500, 0x969a0c) : (0x5d0000, 0x9a0808);
					for ( int i = 0; i < 21; i++ ) RectFill( 234, 3 + i * 2, 12, 1, i >= unlit ? lit : dim );
					gun.Charge.TryFormat( digits, out len );
					digits[len] = '%';
					Text( bar, digits[..(len + 1)], 211, 38, 0x9a9ae7 );
				}
				Pic( bar, gun.Rank, 176, 0 );
				if ( message < 0 )
				{
					for ( int y = 3; y < 40; y++ )
						for ( int x0 = 3; x0 < 40; x0++ )
							for ( int c = 0; c < 3; c++ )
							{
								int i = (y * 320 + x0) * 4 + c;
								bar[i] = (byte)((bar[i] * 20 + (c == 2 ? 24 : 20) * 235 + 127) / 255);
							}
					Text( bar, "ATTACKING:", 41, 7, 0x1c1c1c );
					Text( bar, "ATTACKING:", 40, 6, 0xae0c0c );
					Text( bar, world.attacker.Name, 41, 21, 0x1c1c1c );
					Text( bar, world.attacker.Name, 40, 20, 0xaaaaaa );
				}
				else for ( int i = 0; i < 37; i++ ) panel.AsSpan( i * 436, 436 ).CopyTo( bar.AsSpan( ((i + 3) * 320 + 3) * 4 ) );
				ReadOnlySpan<int> off = [0x340000, 0x3c3c00, 0x002c00, 0x00003c, 0x3c1c00];
				ReadOnlySpan<int> on = [0xc62471, 0xcace28, 0x5dda5d, 0x7979e2, 0xd29150];
				for ( int i = 0; i < 5; i++ ) RectFill( 257 + i * 8, 25, 7, 7, (world.Cards & 1 << i) != 0 ? on[i] : off[i] );
				int score = monitor.Score % 10000000;
				if ( monitor.Score <= 9999999 )
				{
					for ( int i = 6; i >= 0; i-- )
					{
						Pic( bar, i == 6 || score > 0 ? 8 + score % 10 : 7, 256 + 8 * i, 3 );
						score /= 10;
					}
				}
				else Text( bar, current.Roll ? " -ROLL-" : score.ToString().PadLeft( 7 ), 256, 3, 0xffffff );
				Upload( ref bottom, bar, 48 );
			}
			float x = (Screen.Width - 320 * scale) / 2;
			painter.Texture( top, new Rect( x, 0, 320 * scale, 16 * scale ), Color.White, Point );
			painter.Texture( bottom, new Rect( x, Screen.Height - 48 * scale, 320 * scale, 48 * scale ), Color.White, Point );
			if ( message < 0 )
			{
				var portrait = world.Image( -message ).Animations[0].Frames[0].Texture;
				painter.Texture( portrait, new Rect( x + 3 * scale, Screen.Height - 45 * scale, 37 * scale, 37 * scale ), Color.White, Point );
			}
		}

		static void Dot( byte[] buffer, int x, int y, int color )
		{
			int at = (y * 320 + x) * 4;
			if ( (uint)x >= 320 || (uint)at >= buffer.Length ) return;
			buffer[at] = (byte)(color >> 16);
			buffer[at + 1] = (byte)(color >> 8);
			buffer[at + 2] = (byte)color;
			buffer[at + 3] = 255;
		}

		void RectFill( int x, int y, int width, int height, int color )
		{
			for ( int i = 0; i < height; i++ )
				for ( int j = 0; j < width; j++ ) Dot( bar, x + j, y + i, color );
		}
	}
}
