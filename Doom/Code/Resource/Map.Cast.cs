namespace Doom;

partial class MapLoader
{
	private EpisodeEnding.CastMember[] BuildCast()
	{
		var cast = new List<EpisodeEnding.CastMember>();
		Member( "Zombieman", "POSS", "ABCDABEFE", [8, 8, 8, 8, 8, 8, 10, 8, 8], "HIJKL", [5, 5, 5, 5, 15], "DSPODTH1", "DSPOSIT1", (7, "DSPISTOL") );
		Member( "Shotgun Guy", "SPOS", "ABCDABEFE", [6, 6, 6, 6, 6, 6, 10, 10, 10], "HIJKL", [5, 5, 5, 5, 15], "DSPODTH2", "DSPOSIT2", (7, "DSSHOTGN") );
		Member( "Heavy Weapon Dude", "CPOS", "ABCDABEFEFFEFFEFFE", [6, 6, 6, 6, 6, 6, 10, 4, 4, 1, 4, 4, 1, 4, 4, 1, 4, 4], "HIJKLMN", [5, 5, 5, 5, 5, 5, 15], "DSPODTH2", "DSPOSIT2", (7, "DSSHOTGN"), (8, "DSSHOTGN"), (9, "DSSHOTGN"), (10, "DSSHOTGN"), (11, "DSSHOTGN"), (12, "DSSHOTGN"), (13, "DSSHOTGN"), (14, "DSSHOTGN"), (15, "DSSHOTGN"), (16, "DSSHOTGN"), (17, "DSSHOTGN") );
		Member( "Imp", "TROO", "ABCDABEFG", [6, 6, 6, 6, 6, 6, 8, 8, 6], "IJKLM", [8, 8, 6, 6, 15], "DSBGDTH1", "DSBGSIT1", (8, "DSCLAW") );
		Member( "Demon", "SARG", "ABCDABEFG", [4, 4, 4, 4, 4, 4, 8, 8, 8], "IJKLMN", [8, 8, 4, 4, 4, 15], "DSSGTDTH", "DSSGTSIT", (7, "DSSGTATK") );
		Member( "Lost Soul", "SKUL", "ABABABABABABCDCDCDCDCDCD", [6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 10, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4], "FGHIJK", [6, 6, 6, 6, 6, 6], "DSFIRXPL", null, (13, "DSSKLATK") );
		Member( "Cacodemon", "HEAD", "ABCD", [36, 5, 5, 5], "GHIJKL", [8, 8, 8, 8, 8, 15], "DSCACDTH", "DSCACSIT", (2, "DSFIRSHT") );
		Member( "Hell Knight", "BOS2", "ABCDABEFG", [6, 6, 6, 6, 6, 6, 8, 8, 8], "IJKLMNO", [8, 8, 8, 8, 8, 8, 15], "DSKNTDTH", "DSKNTSIT", (7, "DSFIRSHT") );
		Member( "Baron of Hell", "BOSS", "ABCDABEFG", [6, 6, 6, 6, 6, 6, 8, 8, 8], "IJKLMNO", [8, 8, 8, 8, 8, 8, 15], "DSBRSDTH", "DSBRSSIT", (7, "DSFIRSHT") );
		Member( "Arachnotron", "BSPI", "ABCDEFAGHGHGHGH", [26, 6, 6, 6, 6, 3, 20, 4, 5, 4, 5, 4, 5, 4, 4], "JKLMNOP", [20, 7, 7, 7, 7, 7, 15], "DSBSPDTH", "DSBSPSIT", (7, "DSPLASMA"), (9, "DSPLASMA"), (11, "DSPLASMA"), (13, "DSPLASMA") );
		Member( "Pain Elemental", "PAIN", "ABCABCDEF", [6, 6, 6, 6, 6, 6, 5, 5, 6], "HIJKLM", [8, 8, 8, 8, 8, 8], "DSPEDTH", "DSPESIT", (8, "DSSKLATK") );
		Member( "Revenant", "SKEL", "ABCDEFJJKABCDEFGGHI", [4, 4, 4, 4, 4, 4, 1, 10, 20, 4, 4, 4, 4, 4, 4, 1, 6, 6, 6], "LMNOPQ", [7, 7, 7, 7, 7, 15], "DSSKEDTH", "DSSKESIT", (7, "DSSKEATK"), (16, "DSSKESWG"), (18, "DSSKEPCH") );
		Member( "Mancubus", "FATT", "ABCDEFGHIGHIGHIG", [8, 8, 8, 8, 8, 8, 20, 10, 5, 5, 10, 5, 5, 10, 5, 5], "KLMNOPQRST", [6, 6, 6, 6, 6, 6, 6, 6, 6, 15], "DSMANDTH", "DSMANSIT", (7, "DSFIRSHT"), (10, "DSFIRSHT"), (13, "DSFIRSHT") );
		Member( "Arch-vile", "VILE", "ABCDEFGGHIJKLMNOP", [4, 4, 4, 4, 4, 4, 1, 10, 8, 8, 8, 8, 8, 8, 8, 8, 20], "QRSTUVWXYZ", [7, 7, 7, 7, 7, 7, 7, 5, 5, 15], "DSVILDTH", "DSVILSIT", (7, "DSVILATK") );
		Member( "The Spider Mastermind", "SPID", "ABCDEFAGHGHGHGH", [6, 6, 6, 6, 6, 6, 20, 4, 5, 4, 5, 4, 5, 4, 4], "JKLMNOPQRS", [20, 10, 10, 10, 10, 10, 10, 10, 10, 45], "DSSPIDTH", "DSSPISIT", (7, "DSSHOTGN"), (8, "DSSHOTGN"), (9, "DSSHOTGN"), (10, "DSSHOTGN"), (11, "DSSHOTGN"), (12, "DSSHOTGN"), (13, "DSSHOTGN"), (14, "DSSHOTGN") );
		Member( "The Cyberdemon", "CYBR", "ABCDABEFEFEF", [6, 6, 6, 6, 6, 6, 6, 12, 12, 12, 12, 12], "HIJKLMNOP", [10, 10, 10, 10, 10, 10, 10, 10, 45], "DSCYBDTH", "DSCYBSIT", (7, "DSRLAUNC"), (9, "DSRLAUNC"), (11, "DSRLAUNC") );
		Member( "Our Hero", "PLAY", "ABCDABCDABCDE", [4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 12], "HIJKLMN", [10, 10, 10, 10, 10, 10, 15], "DSPLDETH", null, (12, "DSDSHTGN") );
		return cast.ToArray();

		void Member( string name, string sprite, string active, int[] activeTics, string death, int[] deathTics, string deathSound, string sightSound, params (int Index, string Sound)[] cues )
		{
			var alive = Frames( sprite, active, activeTics );
			if ( alive.Length == active.Length )
				foreach ( var cue in cues ) alive[cue.Index] = alive[cue.Index] with { Sound = LoadSound( cue.Sound ) };
			var dying = Frames( sprite, death, deathTics );
			if ( alive.Length > 0 && dying.Length > 0 )
				cast.Add( new( name, alive, dying, LoadSound( deathSound ), sightSound is null ? null : LoadSound( sightSound ) ) );
		}

		EpisodeEnding.CastFrame[] Frames( string sprite, string letters, int[] tics )
		{
			var frames = new List<EpisodeEnding.CastFrame>( letters.Length );
			for ( int i = 0; i < letters.Length; ++i )
			{
				if ( !Wads.TryFindSpriteFrame( sprite, letters[i], 1, out var frame ) ) continue;
				var patch = frame.Patch;
				var path = Host.Url( GameMount.SpritePath( patch.Lump.Wad.Name, patch.Name ), "vtex" );
				frames.Add( new( path, new Vector2( patch.LeftOffset, patch.TopOffset ), tics[i], frame.Flipped ) );
			}
			return frames.ToArray();
		}
	}
}
