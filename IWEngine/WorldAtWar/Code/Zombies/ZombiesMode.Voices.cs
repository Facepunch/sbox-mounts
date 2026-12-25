namespace WorldAtWar;

// What the characters say, and when. Dempsey, Nikolai, Takeo and Richtofen follow the last two maps, and the Marines follow Verrückt.
public sealed partial class ZombiesMode
{
	const float VoiceHeight = 60, FriendReach = 500, UsualPause = 0.25f, AmmoPause = 20, AmmoCheck = 0.5f, OutWait = 2, StreakTime = 5, WarnReach = 70, WarnTime = 1.5f, CrowdReach = 250;
	const int FewRounds = 5, StreakKills = 4, Crowd = 5, MostLines = 30;

	/// <summary>Only one of them speaks at a time, on the host.</summary>
	TimeUntil _quiet;
	int _voiceGame;
	/// <summary>Everybody says all of their lines for something before they repeat one.</summary>
	readonly Dictionary<string, List<string>> _unsaid = [];
	readonly Dictionary<Guid, (int Kills, TimeUntil Ends)> _streaks = [];
	readonly Dictionary<string, float> _waiting = [];
	readonly Dictionary<Guid, (Gun Gun, TimeUntil Sure)> _empty = [];
	TimeUntil _nextAmmoCheck, _nextAmmoTalk, _nextCrowdCheck;

	void ResetVoices()
	{
		_voiceGame++;
		_quiet = 0;
		_unsaid.Clear();
		_streaks.Clear();
		_waiting.Clear();
		_empty.Clear();
		(_nextAmmoTalk, _nextCrowdCheck) = (0, 1);
	}

	/// <summary>How the names of somebody's lines begin, or null when they have none.</summary>
	string VoiceOf( PlayerController player )
	{
		var who = CharacterOf( player );
		// Nobody speaks on the first map, unless they picked who they are
		if ( Map?.Map == "nacht_der_untoten" && WishOf( IdOf( player ) ) is Survivor.Original ) return null;
		return who switch
		{
			>= Survivor.Dempsey and <= Survivor.Richtofen => $"plr_{who - Survivor.Dempsey}_",
			>= Survivor.Marine1 and <= Survivor.Marine4 => $"{SoundLibrary.Marine}{who - Survivor.Marine1}_",
			_ => null
		};
	}

	bool IsMarine( PlayerController player ) => CharacterOf( player ) >= Survivor.Marine1;

	/// <summary>Say one of the lines that a character has for something, unless someone else is speaking by then.</summary>
	/// <param name="pause">How long nobody says anything after it.</param>
	/// <param name="answer">What friends and rivals nearby may answer.</param>
	internal void Talk( PlayerController player, string line, float delay, float pause = UsualPause, string answer = null )
	{
		if ( !player.IsValid() || VoiceOf( player ) is not { } voice || !HasLines( voice + line ) ) return;
		if ( delay > 0 ) _padPlans.Add( (delay, () => _ = SayNow( player, voice + line, pause, answer )) );
		else _ = SayNow( player, voice + line, pause, answer );
	}

	static bool HasLines( string line ) => LinesOf( line ).Any();
	static IEnumerable<string> LinesOf( string line ) => Mount?.Sounds is { } sounds ? Enumerable.Range( 0, MostLines ).Select( x => $"{line}_{x}" ).Where( sounds.Has ) : [];

	async Task SayNow( PlayerController player, string line, float pause, string answer )
	{
		if ( !_quiet || !player.IsValid() || Mount?.Sounds is not { } sounds ) return;
		if ( !_unsaid.TryGetValue( line, out var left ) || left.Count == 0 ) _unsaid[line] = left = [.. LinesOf( line )];
		if ( left.Count == 0 ) return;
		var pick = Game.Random.FromList( left );
		left.Remove( pick );
		// Nobody else begins while it's being unpacked
		_quiet = 10;
		int game = _voiceGame;
		await sounds.Ready( pick );
		if ( Current != this || game != _voiceGame ) return;
		if ( !player.IsValid() )
		{
			_quiet = 0;
			return;
		}
		Speak( player, pick );
		float length = sounds.LengthOf( pick ) is > 0 and var known ? known : 2;
		_quiet = length + pause;
		if ( answer is not null ) _padPlans.Add( (length + pause + 0.05f, () => Answer( player, answer, 0 )) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Speak( PlayerController player, string line ) => _ = Voice( player, line );

	static async Task Voice( PlayerController player, string line )
	{
		if ( Mount?.Sounds is not { } sounds ) return;
		await sounds.Ready( line );
		if ( player.IsValid() ) sounds.Play( line, player.GameObject, Vector3.Up * VoiceHeight );
	}

	/// <summary>Whoever they look up to or can't stand has something to say about it.</summary>
	/// <param name="answer">What comes after "hr" or "riv" in the names of the lines, with a star for that.</param>
	void Answer( PlayerController player, string answer, float delay )
	{
		if ( !player.IsValid() ) return;
		// The game has another order for shots in the head
		bool head = answer.EndsWith( "headdist" );
		(Survivor Hero, Survivor Rival)? others = CharacterOf( player ) switch
		{
			Survivor.Dempsey => head ? (Survivor.Takeo, Survivor.Richtofen) : (Survivor.Nikolai, Survivor.Richtofen),
			Survivor.Nikolai => (Survivor.Richtofen, Survivor.Takeo),
			Survivor.Takeo => (Survivor.Dempsey, Survivor.Nikolai),
			Survivor.Richtofen => head ? (Survivor.Nikolai, Survivor.Dempsey) : (Survivor.Takeo, Survivor.Dempsey),
			_ => null
		};
		if ( others is not { } two ) return;
		var near = Alive( Scene ).Where( x => x != player && !IsDown( x ) && x.WorldPosition.Distance( player.WorldPosition ) < FriendReach ).ToArray();
		var (hero, rival) = (near.FirstOrDefault( x => CharacterOf( x ) == two.Hero ), near.FirstOrDefault( x => CharacterOf( x ) == two.Rival ));
		bool friendly = hero.IsValid() && (!rival.IsValid() || Game.Random.Int( 1 ) == 0);
		if ( (friendly ? hero : rival) is { } other && other.IsValid() ) Talk( other, answer.Replace( "*", friendly ? "hr" : "riv" ), delay );
	}

	static bool Lucky( int percent ) => Game.Random.Int( 0, 99 ) < percent;

	/// <summary>Somebody killed a zombie, on the host.</summary>
	void TalkAboutKill( PlayerController player, WarZombie zombie, TagSet how, GameObject weapon )
	{
		CountStreak( player );
		if ( VoiceOf( player ) is null ) return;
		if ( IsMarine( player ) ) TalkLikeMarine( player, zombie, how );
		else TalkOfKill( player, zombie, how, weapon );
		if ( zombie.Bitten == IdOf( player ) ) Talk( player, "vox_dmg_close", 0 );
	}

	void TalkLikeMarine( PlayerController player, WarZombie zombie, TagSet how )
	{
		float distance = player.WorldPosition.Distance( zombie.WorldPosition );
		if ( InstaKill )
		{
			if ( how.Has( "slash" ) ) Talk( player, "vox_melee_insta", 0, 2 );
		}
		else if ( distance < 64 ) Talk( player, "vox_close", 0, 0.5f );
		else if ( how.Has( GunHit.HeadTag ) && how.Has( "bullet" ) && distance > 400 ) Talk( player, "vox_kill_headdist", 0, 0.5f );
	}

	void TalkOfKill( PlayerController player, WarZombie zombie, TagSet how, GameObject weapon )
	{
		float distance = player.WorldPosition.Distance( zombie.WorldPosition );
		bool cut = how.Has( "slash" ), head = how.Has( GunHit.HeadTag ), blast = how.Has( "explosion" );
		if ( how.Has( "shock" ) ) return;
		if ( head && !InstaKill )
		{
			if ( !how.Has( "bullet" ) && !cut ) return;
			if ( distance > 450 )
			{
				Talk( player, "vox_kill_headdist", 0 );
				Answer( player, "vox_resp_*_headdist", 2 );
				return;
			}
		}
		if ( BagOf( player )?.ActiveItem is Gun { Kind.IsRayGun: true } )
		{
			if ( !InstaKill && distance > 348 && Lucky( 28 ) ) Talk( player, "vox_kill_ray", 0, 0.05f );
			return;
		}
		if ( how.Has( "burn" ) )
		{
			Talk( player, "vox_kill_flame", 0, 0.5f );
			return;
		}
		if ( InstaKill )
		{
			if ( cut ) Talk( player, "vox_insta_melee", 0 );
			else if ( blast && weapon.IsValid() && weapon.GetComponent<Gun>().IsValid() ) Talk( player, "vox_kill_explo", 0 );
			return;
		}
		if ( !cut && !head && zombie.HasLostLegs )
		{
			if ( Lucky( 15 ) ) Talk( player, "vox_crawl_kill", 0 );
			return;
		}
		if ( cut && player.GetComponentsInChildren<Knife>( true ).Any( x => x.Kind?.Gear == Gear.Bowie ) )
		{
			if ( Lucky( 25 ) ) Talk( player, "vox_kill_bowie", 0 );
			return;
		}
		if ( blast )
		{
			bool monkey = weapon.IsValid() && weapon.GetComponent<Grenade>() is { IsMonkey: true };
			Talk( player, monkey ? "vox_kill_monkey" : "vox_kill_explo", 0 );
			return;
		}
		if ( distance < 64 && Lucky( 40 ) ) Talk( player, "vox_close", 0, 1 );
	}

	/// <summary>A few kills right after each other.</summary>
	void CountStreak( PlayerController player )
	{
		var id = IdOf( player );
		var streak = _streaks.TryGetValue( id, out var old ) && !old.Ends ? old : (Kills: 0, Ends: (TimeUntil)StreakTime);
		streak.Kills++;
		if ( streak.Kills >= StreakKills )
		{
			Talk( player, "vox_killstreak", 0.1f );
			_streaks.Remove( id );
		}
		else _streaks[id] = streak;
	}

	/// <summary>A zombie lost something and goes on without it.</summary>
	internal void TalkAboutLimb( GameObject source, bool legs )
	{
		if ( !IsPlaying || PlayerFrom( source ) is not { } player ) return;
		if ( legs ? Lucky( 10 ) : Lucky( 3 ) ) Talk( player, legs ? "vox_crawl_spawn" : "vox_shoot_limb", 0, UsualPause, legs ? "vox_*_resp_cspawn" : null );
	}

	/// <summary>One shot of the Wunderwaffe got a lot of them.</summary>
	internal void TalkAboutArcs( GameObject source )
	{
		if ( IsPlaying && PlayerFrom( source ) is { } player ) Talk( player, "vox_kill_tesla", 0 );
	}

	/// <summary>Someone has a new weapon.</summary>
	void TalkAboutGun( PlayerController player, string gun )
	{
		if ( !IsPlaying || LineAbout( gun, IsMarine( player ) ) is not { } line ) return;
		Talk( player, line, 0, line == "vox_monkey" ? UsualPause : 0.05f, line == "vox_monkey" ? "vox_*_resp_monk" : null );
	}

	/// <summary>What the game has them say about a weapon.</summary>
	static string LineAbout( string gun, bool marine )
	{
		bool any( params string[] names ) => names.Any( x => gun.Contains( x, StringComparison.OrdinalIgnoreCase ) );
		if ( any( "bowie" ) ) return "vox_bowie";
		if ( any( "dirty_harry" ) ) return marine ? "vox_crappy" : "vox_357";
		if ( any( "357" ) ) return "vox_357";
		if ( any( "colt", "nambu", "tokarev", "walther", "molotov" ) ) return "vox_crappy";
		// The others say about these what they say about the PPSh
		if ( any( "ptrs", "kar98k_scoped", "mosin_rifle_scoped", "springfield_scoped", "type99_rifle_scoped" ) ) return marine ? "vox_sniper" : "vox_ppsh";
		if ( any( "doublebarrel", "shotgun" ) ) return "vox_shotgun";
		if ( any( "ray_gun" ) ) return "vox_raygun";
		if ( any( "flamethrower" ) ) return "vox_flame";
		if ( any( "bar_", "_bar" ) || gun == "bar" ) return marine ? "vox_mg" : "vox_bar";
		if ( any( "30cal", "dp28", "fg42", "mg42", "type99_lmg" ) ) return "vox_mg";
		if ( marine ) return null;
		return any( "stg44" ) ? "vox_mg" : any( "mp40" ) ? "vox_mp40" : any( "ppsh" ) ? "vox_ppsh" : any( "panzerschrek" ) ? "vox_panzer" : any( "tesla" ) ? "vox_tesla" : any( "cymbal_monkey", "satchel" ) ? "vox_monkey" : null;
	}

	void TalkAboutPerk( PlayerController player, Perk perk )
	{
		string name = perk switch { Perk.Juggernog => "jugga", Perk.SpeedCola => "speed", Perk.QuickRevive => "revive", Perk.DoubleTap => "doubletap", _ => null };
		if ( IsPlaying && name is not null ) Talk( player, $"vox_perk_{name}", SipTime );
	}

	/// <summary>How long it takes to drink a bottle.</summary>
	const float SipTime = 2.5f;

	void TalkAboutPower( PlayerController player, PowerUpKind kind )
	{
		string name = kind switch { PowerUpKind.Nuke => "nuke", PowerUpKind.InstaKill => "insta", PowerUpKind.MaxAmmo => "ammo", PowerUpKind.DoublePoints => "double", PowerUpKind.Carpenter => "carp", _ => null };
		if ( IsPlaying && name is not null ) Talk( player, $"vox_powerup_{name}", Game.Random.Float( 1, 2 ), 0 );
	}

	/// <summary>Someone wanted what they can't pay for.</summary>
	[Rpc.Host]
	static void Miss( PlayerController player, string id )
	{
		if ( Current is not { IsPlaying: true } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( mode.Scene.GetAllComponents<IShop>().FirstOrDefault( x => x.Id == id ) is PerkMachine ) mode.Talk( player, "vox_nomoney_perk", 0 );
		else if ( Lucky( 50 ) ) mode.Talk( player, "vox_gen_sigh", 0.25f );
	}

	/// <summary>What they say about how things are, on the host.</summary>
	void TendVoices()
	{
		if ( !IsPlaying ) return;
		if ( _nextAmmoCheck )
		{
			_nextAmmoCheck = AmmoCheck;
			CheckAmmo();
			if ( !HasPower ) WarnOfPower();
		}
		if ( !_nextCrowdCheck ) return;
		_nextCrowdCheck = 1;
		var players = Alive( Scene ).Where( x => !IsDown( x ) ).ToArray();
		if ( players.Length < 2 ) return;
		foreach ( var player in players )
			if ( _horde.Count( x => x.Zombie.IsValid() && x.Zombie.WorldPosition.Distance( player.WorldPosition ) < CrowdReach ) >= Crowd && Lucky( 25 ) ) Talk( player, "vox_oh_shit", 0, UsualPause, "vox_*_resp_ohshit" );
	}

	void CheckAmmo()
	{
		foreach ( var player in Alive( Scene ) )
		{
			var id = IdOf( player );
			if ( IsDown( player ) || BagOf( player )?.ActiveItem is not Gun { HasClip: true, Kind.Overheats: false } gun )
			{
				_empty.Remove( id );
				continue;
			}
			int left = gun.Clip1 + SpareAmmo( player, gun );
			if ( left > 0 ) _empty.Remove( id );
			if ( left is > 0 and < FewRounds && _nextAmmoTalk )
			{
				_nextAmmoTalk = AmmoPause;
				Talk( player, "vox_ammo_low", 0 );
			}
			if ( left > 0 ) continue;
			// It may be nothing but a change of weapons
			if ( !_empty.TryGetValue( id, out var empty ) || empty.Gun != gun ) _empty[id] = (gun, OutWait);
			else if ( empty.Sure )
			{
				_empty[id] = (gun, AmmoPause);
				Talk( player, "vox_ammo_out", 0 );
			}
		}
	}

	/// <summary>Someone who keeps standing in front of a machine without power says something about that, once for each.</summary>
	void WarnOfPower()
	{
		foreach ( var machine in Scene.GetAllComponents<PerkMachine>().Cast<IShop>().ToArray() )
		{
			float waited = _waiting.GetValueOrDefault( machine.Id );
			if ( waited < 0 ) continue;
			var player = Alive( Scene ).FirstOrDefault( x => machine.Counters.Any( y => y.Distance( x.WorldPosition ) < WarnReach ) );
			_waiting[machine.Id] = player.IsValid() ? waited + AmmoCheck : 0;
			if ( !player.IsValid() || waited + AmmoCheck < WarnTime ) continue;
			_waiting[machine.Id] = -1;
			Talk( player, "vox_start", 0, 2 );
		}
	}

	/// <summary>Someone says something about the hounds that are coming.</summary>
	void TalkAboutHounds()
	{
		if ( Game.Random.FromArray( Alive( Scene ).ToArray() ) is { } player ) Talk( player, "vox_dog_spawn", 4 );
	}
}
