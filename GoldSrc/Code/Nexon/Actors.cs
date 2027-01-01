using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

internal sealed record NexonActor( NpcDefinitionAttribute Definition, float? SightRange, float AttackInterval, float Armor, Color? Tint = null, NpcSounds Sounds = null, int[] IdleSequences = null, int TalkSequence = -1, int Team = 0, string HeldModel = null, float? OriginHeight = null, int AnimationType = 0, string BehaviorTree = null );

public sealed partial class NexonMount
{
	internal Dictionary<string, NexonActor> Actors { get; } = new( StringComparer.OrdinalIgnoreCase );

	IEnumerable<string[]> Rows( string path )
	{
		if ( FindFile( path ) is not { } file ) yield break;
		using var lines = new StreamReader( OpenContent( file ) );
		lines.ReadLine();
		while ( lines.ReadLine() is { } line )
			if ( line.Length > 0 ) yield return line.Split( ',' );
	}

	const string Labels = "resource/cso_na_en.txt";
	string labelIndex;

	Dictionary<string, string> ActorTitles( HashSet<string> titleKeys )
	{
		var names = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( FindFile( Labels ) is not { } file ) return names;

		// Only a handful of the strings in the localization table name NPCs.
		var keys = Encoding.UTF8.GetBytes( string.Join( '\n', titleKeys.Order() ) );
		var cacheKey = $"{labelIndex}:actors:{Convert.ToHexString( SHA256.HashData( keys ) )}";
		try
		{
			if ( Sandbox.FileSystem.Cache.TryGet( cacheKey, out var bytes ) &&
				JsonSerializer.Deserialize<Dictionary<string, string>>( bytes ) is { } cached )
				return new( cached, StringComparer.OrdinalIgnoreCase );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or JsonException )
		{
			Log.Trace( $"Could not read actor titles: {e.Message}" );
		}

		using var lines = new StreamReader( OpenContent( file ), detectEncodingFromByteOrderMarks: true );
		while ( lines.ReadLine() is { } line )
		{
			var text = line.AsSpan().Trim();
			if ( text.Length < 3 || text[0] != '"' ) continue;
			int endKey = text[1..].IndexOf( '"' ) + 1;
			if ( endKey < 2 ) continue;
			var key = text[1..endKey];
			const string prefix = "Vxl_Name_";
			if ( key.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) key = key[prefix.Length..];
			else if ( !key.StartsWith( "CSO_", StringComparison.OrdinalIgnoreCase ) ) continue;
			var name = key.ToString();
			if ( titleKeys.Contains( name ) ) names.TryAdd( name, text[(endKey + 1)..].Trim().Trim( '"' ).ToString() );
		}

		try
		{
			Sandbox.FileSystem.Cache.Set( cacheKey, JsonSerializer.SerializeToUtf8Bytes( names ) );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"Could not cache actor titles: {e.Message}" );
		}
		return names;
	}

	static string BossTitleKey( string name )
	{
		var token = name switch
		{
			"prototype_phobos" => "phobos",
			"siezetype_phobos" => "seizetypephobos",
			_ => name.Replace( "_", "" ).Replace( " ", "" )
		};
		return $"CSO_{token}_msg";
	}

	internal override void MountActors( MountContext context, NpcRegistry registry )
	{
		Actors.Clear();
		var partners = FindFile( "resource/partner/partner_bot_class.json" ) is { } profiles
			? Json.Deserialize<PartnerRoster>( ReadText( profiles ) ).Partner : [];
		var bosses = Rows( "maps/zbs_zt_devtest.csv" ).ToArray();
		var titleKeys = partners.Select( p => p.BtnName.TrimStart( '#' ) ).Append( "CSO_ZS_Follower_0" )
			.Concat( bosses.Where( row => row.Length > 18 ).Select( row => BossTitleKey( row[18] ) ) );
		var monsters = Rows( "voxel/voxel_monster.csv" ).Where( row => row.Length >= 14 ).ToArray();
		var quests = Rows( "voxel/voxel_quest_npc.csv" ).Where( row => row.Length >= 3 ).ToArray();
		var keys = new Dictionary<string, string>();
		foreach ( var row in Rows( "voxel/voxel_list.csv" ) )
			if ( row.Length >= 2 ) keys.TryAdd( row[0], row[1] );
		var names = ActorTitles( titleKeys.Concat( monsters.Select( row => keys.GetValueOrDefault( row[1], row[2] ) ) )
			.Concat( quests.Select( row => row[1] ) ).ToHashSet( StringComparer.OrdinalIgnoreCase ) );

		foreach ( var row in monsters )
		{
			if ( FindFile( row[3] ) is not { } model ) continue;
			string id = $"studio_{row[1]}";
			float Number( int column ) => float.Parse( row[column], CultureInfo.InvariantCulture );
			var speed = Number( 9 );
			var gasTurret = row[2] == "GasTurret";
			var (radius, height, originHeight) = row[2] switch
			{
				"Boss_ProtoPhobos" => (55, 192, (float?)32),
				"GasTurret" => (19, 100, null),
				_ => (16, 72, null)
			};
			var def = new NpcDefinitionAttribute( id, row[3], MonsterClass.AlienMonster, Number( 7 ), radius, height, speed )
			{
				Attack = NpcAttack.Melee, Damage = Number( 10 ), Range = Number( 11 ),
				IdleSequence = "idle1", AttackSequence = "attack1",
				Movement = speed > 0 ? NpcMovement.Ground : NpcMovement.Stationary
			};
			NpcSounds sounds = null;
			Type actorType = typeof( StudioMonster );
			var animationType = row.Length > 15 && int.TryParse( row[15], out var type ) ? type : 0;
			if ( row[2] is "NormalZombie" or "NormalZombie2" or "RunnerZombie" or "Shelter_Normal" )
			{
				if ( animationType == 1 ) def.IdleSequence = "idle3";
				actorType = row[2] == "Shelter_Normal" ? typeof( StudioZombie ) : typeof( RushingZombie );
			}
			else if ( row[2] == "Boss_ProtoPhobos" ) actorType = typeof( ProtoPhobos );
			else if ( row[2] == "A101AR" )
			{
				def.Attack = NpcAttack.Bullet;
				def.StrikeEvents = [5001];
				sounds = new( Attack: "studio/monster/a101ar_attack.wav" );
				actorType = typeof( RifleTrooper );
			}
			else if ( row[2] == "A104RL" )
			{
				def.Attack = NpcAttack.Projectile;
				def.ProjectileModel = "models/rpgrocket.mdl";
				def.StrikeEvents = [5001];
				sounds = new( Attack: "studio/monster/a104rl_attack.wav" );
				actorType = typeof( RocketTrooper );
			}
			else if ( gasTurret )
			{
				def.Attack = NpcAttack.Bullet;
				def.AttackSequence = "fire";
				actorType = typeof( PlagueTurret );
			}
			else if ( row[2] is "HooliganThrow" or "Snowman" )
			{
				def.Attack = NpcAttack.Projectile;
				var snow = row[2] == "Snowman";
				def.ProjectileModel = snow ? "models/vxl_monster/vxl_monster_snowball.mdl" : "models/vxl_monster/vxl_monster_hooligan_can.mdl";
				sounds = new( Hit: snow ? "studio/monster/snow_impact.wav" : "studio/monster/hooligan_attack_impact.wav" );
				def.StrikeEvents = [5012];
				actorType = typeof( Thrower );
			}
			string key = keys.GetValueOrDefault( row[1], row[2] );
			Add( context, model, key, new( def, Number( 13 ), Number( 12 ), Number( 8 ), Sounds: sounds, OriginHeight: originHeight, AnimationType: animationType, BehaviorTree: row[2] ), (int)Number( 5 ), (int)Number( 6 ), actorType );
		}

		foreach ( var row in quests )
		{
			var key = row[1].ToLowerInvariant();
			var stem = key.Replace( "_scenariotx_", "_" );
			int body = 0, skin = 0;
			var separator = stem.LastIndexOf( '_' );
			if ( separator >= 0 && int.TryParse( stem.AsSpan( separator + 1 ), out int variant ) )
			{
				stem = stem[..separator];
				if ( stem == "vxl_npc_mascot" ) skin = variant - 1;
				else body = variant - 1;
			}
			string relative = $"models/quest_npc/{stem}.mdl";
			if ( FindFile( relative ) is not { } model ) continue;
			var def = new NpcDefinitionAttribute( $"studio_{row[0]}", relative, MonsterClass.HumanPassive, 100, 16, 72, 0 )
				{ Movement = NpcMovement.Stationary, IdleSequence = "idle" };
			var idle = row.Skip( 2 ).FirstOrDefault( field => field.StartsWith( "idle=", StringComparison.OrdinalIgnoreCase ) );
			var indices = idle?[5..].Split( '/' ).Select( index => int.Parse( index, CultureInfo.InvariantCulture ) ).ToArray();
			var talk = row.Skip( 2 ).FirstOrDefault( field => field.StartsWith( "talk=", StringComparison.OrdinalIgnoreCase ) );
			Add( context, model, key, new( def, 0, 0, 0, IdleSequences: indices, TalkSequence: talk is null ? -1 : int.Parse( talk[5..], CultureInfo.InvariantCulture ) ), body, skin, typeof( QuestNpc ) );
		}

		const string escortModel = "models/player/choijiyoon/choijiyoon.mdl";
		if ( FindFile( escortModel ) is { } escort )
		{
			var def = new NpcDefinitionAttribute( "zs_follower", escortModel, MonsterClass.PlayerAlly, 100, 16, 72, 250 ) { IdleSequence = "idle1" };
			Add( context, escort, names.GetValueOrDefault( "CSO_ZS_Follower_0", "Ji Yoon Choi" ), new( def, null, 0, 0 ), 0, 0, typeof( Follower ) );
		}

		foreach ( var profile in partners )
		{
			var name = profile.PanelName.ToLowerInvariant();
			var relative = $"models/player/{name}/{name}.mdl";
			if ( FindFile( relative ) is not { } model ) continue;
			var handgun = profile.TeamID switch { 1 => "glock18", 2 => "usp", _ => null };
			if ( handgun is null || FindFile( $"models/p_{handgun}.mdl" ) is not { } weapon ) continue;
			// Partner stats increase player health and weapon movement speed by a percentage.
			var health = 100 + profile.Health;
			var speed = MathF.Min( 320, 250 * (1 + profile.Speed / 100) );
			var def = new NpcDefinitionAttribute( $"partner_{profile.ModelID}", relative, MonsterClass.PlayerAlly, health, 16, 72, speed )
			{
				Attack = NpcAttack.Bullet, Range = 1000, Damage = handgun == "usp" ? 34 : 25,
				IdleSequence = "ref_aim_onehanded", AttackSequence = "ref_shoot_onehanded", StrikeEvents = [5001]
			};
			var sounds = new NpcSounds( Attack: handgun == "usp" ? "weapons/usp_unsil-1.wav" : "weapons/glock18-1.wav" );
			Add( context, model, profile.BtnName.TrimStart( '#' ), new( def, null, 0, 0, Sounds: sounds, Team: profile.TeamID, HeldModel: weapon ), 0, 0, typeof( Partner ) );
		}

		AddScenario( context, Rows( "maps/zbs_zt_zsh_shelter.csv" ), "shelter" );
		AddScenario( context, bosses, "scenario" );

		void AddScenario( MountContext mount, IEnumerable<string[]> rows, string prefix )
		{
			foreach ( var row in rows )
			{
				if ( row.Length < 12 ) continue;
				var appearance = row[1].ToLowerInvariant();
				// These encounter identifiers differ from the shipped model filenames.
				var modelName = appearance switch { "krakenbody" => "kraken_body", "infectedrex" => "rex", _ => appearance };
				var relative = $"models/monster/{modelName}.mdl";
				if ( FindFile( relative ) is null ) relative = $"models/player/{appearance}/{appearance}.mdl";
				if ( FindFile( relative ) is not { } model ) continue;

				float Number( int column ) => float.Parse( row[column], CultureInfo.InvariantCulture );
				var kraken = appearance is "krakenbody" or "kraken_tentacle";
				var (radius, height, originHeight) = kraken ? (140, 300, (float?)0) : (16, 72, null);
				var def = new NpcDefinitionAttribute( $"{prefix}_{row[0]}", relative, MonsterClass.AlienMonster, Number( 5 ), radius, height, Number( 7 ) )
				{
					// The Kraken body attacks through encounter phases and has no standalone melee strike.
					Attack = appearance != "krakenbody" && Number( 2 ) > 0 && Number( 3 ) > 0 ? NpcAttack.Melee : NpcAttack.None,
					Damage = Number( 2 ), Range = Number( 3 ),
					Movement = Number( 7 ) > 0 ? NpcMovement.Ground : NpcMovement.Stationary,
					IdleSequence = appearance switch { "krakenbody" => "idle", "kraken_tentacle" => "idleA", _ => "zbs_idle1" },
					AttackSequence = appearance == "kraken_tentacle" ? "smash" : "zbs_attack_walk"
				};
				var rgb = row[11].Split( ' ', StringSplitOptions.RemoveEmptyEntries );
				var tint = new Color( byte.Parse( rgb[0] ) / 255f, byte.Parse( rgb[1] ) / 255f, byte.Parse( rgb[2] ) / 255f );
				var title = row.Length > 18 ? names.GetValueOrDefault( BossTitleKey( row[18] ), row[18].Replace( '_', ' ' ).ToTitleCase() )
					: $"{appearance.Replace( '_', ' ' ).ToTitleCase()} (Shelter {row[0]})";
				var actorType = kraken ? typeof( Kraken ) : typeof( ScenarioZombie );
				Add( mount, model, title, new( def, null, Number( 4 ), Number( 6 ), tint, OriginHeight: originHeight ), 0, 0, actorType );
			}
		}

		foreach ( var (id, source, title, skin) in new[] {
			("hostage", "hostage", "Hostage", 0), ("hostage_skin1", "hostage", "Hostage (Alternate)", 1),
			("hostage_scientist", "scientist", "Scientist Hostage", 0) } )
		{
			var relative = $"models/{source}.mdl";
			if ( FindFile( relative ) is not { } model ) continue;
			var def = new NpcDefinitionAttribute( id, relative, MonsterClass.HumanPassive, 100, 10, 62, 200 ) { IdleSequence = "idle_1" };
			Add( context, model, title, new( def, 0, 0, 0 ), 0, skin, typeof( Hostage ) );
		}

		void Add( MountContext mount, string model, string key, NexonActor data, int body, int skin, Type type = null )
		{
			var def = data.Definition;
			Actors.Add( def.ClassName, data );
			registry.AddModel( def.Model, def );
			var projectile = def.ProjectileModel is { } path ? FindFile( path ) : null;
			var prefab = new NpcPrefabLoader( Game.TypeLibrary.GetType( type ?? typeof( Actor ) ), def, model, projectile,
				title: names.GetValueOrDefault( key, key ), bodyGroup: body, skin: skin,
				alignModelToFloor: def.Movement is NpcMovement.Ground or NpcMovement.Stationary );
			prefab.Tags.Add( "npc" );
			mount.Add( ResourceType.PrefabFile, $"entities/npcs/{def.ClassName}.prefab", prefab );
		}
	}
}
