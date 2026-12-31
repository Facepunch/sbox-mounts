using Sandbox;

namespace ShadowsOfTheEmpire;

public sealed class PickupFeedback : Component
{
	internal const string Alphabet = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
	readonly (string Text, float Until)[] messages = new (string, float)[3];
	SoundHandle cue;
	JetFlight noise;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	internal static void Send( PlayerController player, int kind, int amount, bool train )
	{
		if ( !player.IsValid() || player.IsProxy || !player.Scene.Camera.IsValid() ) return;
		PickupFeedback hud = null;
		foreach ( var active in player.Scene.GetAllComponents<PickupFeedback>() ) { hud = active; break; }
		if ( !hud.IsValid() )
		{
			var obj = new GameObject( true, "SOTE pickup notice" ) { NetworkMode = NetworkMode.Never };
			hud = obj.AddComponent<PickupFeedback>();
		}
		hud.Show( kind, amount, train );
	}

	void Show( int kind, int amount, bool train )
	{
		string text = kind switch
		{
			2 => train || amount >= 100 ? "Full Health" : $"{PickupGrant.Amount( kind, amount, LevelData.PickupDifficulty )} Health",
			3 => "Invincibility", 4 => "Extra Life", 13 => "Pulse Cannon", 14 => "Flamethrower",
			15 => "Seekers", 16 => "Stunner", 17 => "Disruptor", 21 => "Challenge Point", _ => null
		};
		if ( text != null )
		{
			messages[2] = messages[1];
			messages[1] = messages[0];
			messages[0] = (text, Time.Now + (train ? 7 : 2));
		}
		string name = kind switch { 2 => "chime4", 3 => "invuln", 4 or 21 => "beeps", 8 or 11 => "seekpu", _ => "stunpu" };
		var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		if ( file == null || !file.IsValid ) return;
		cue?.Stop();
		cue = Sound.Play( new SoundEvent { Sounds = [file], UI = true } );
		if ( cue == null ) return;
		cue.ListenLocal = true;
		cue.Volume = kind is >= 13 and <= 17 ? WeaponAudio.Gain( 30000 ) : 30000 / 32700f;
		cue.Pitch = kind == 3 ? .8f : 1;
	}

	protected override void OnPreRender()
	{
		if ( messages[0].Until <= Time.Now || !Scene.Camera.IsValid() ||
			ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ||
			Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount mount ) return;
		var glyphs = mount.PickupFont();
		using var painter = Scene.Camera.BeginHud();
		float scale = painter.Bounds.Height / 240f;
		for ( int i = 0; i < messages.Length; i++ )
		{
			var (text, until) = messages[i];
			if ( until <= Time.Now || text == null ) continue;
			float x = painter.Bounds.Right - 36 * scale;
			foreach ( char c in text ) x -= glyphs[Alphabet.IndexOf( c )].Advance * scale;
			var tint = new Color( 64 * noise.Roll() / 255, (200 + 55 * noise.Roll()) / 255,
				64 * noise.Roll() / 255, System.Math.Min( 1, (until - Time.Now) * .5f ) );
			foreach ( char c in text )
			{
				var g = glyphs[Alphabet.IndexOf( c )];
				if ( g.Image != null ) painter.Texture( g.Image, new Rect( x + g.X * scale, (172 - i * 10 + g.Y) * scale,
					g.Image.Width * scale, g.Image.Height * scale ), tint );
				x += g.Advance * scale;
			}
		}
	}

	protected override void OnDestroy() => cue?.Stop();
}
