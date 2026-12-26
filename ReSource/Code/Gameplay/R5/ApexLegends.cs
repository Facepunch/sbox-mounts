using System;

namespace Respawn.R5;

public enum ApexLegendClass { Assault, Skirmisher, Recon, Support, Controller, Special }

public enum ApexLegendId
{
	Wraith, Octane, Pathfinder, Horizon, Mirage, Valkyrie, Revenant, Alter,
	Bangalore, Fuse, Ash, MadMaggie, Ballistic,
	Bloodhound, Crypto, Seer, Vantage,
	Lifeline, Gibraltar, Loba, Newcastle, Conduit,
	Caustic, Wattson, Rampart, Catalyst,
	Sparrow, Axle,
	Dummie, DummieRed, DummieGreen, DummieBlue, DummieBlack, DummieYellow, DummiePurple,
	Shadow
}

public sealed record ApexLegendDef(
	ApexLegendId Id,
	string Name,
	ApexLegendClass Class,
	Color Accent,
	string PassiveName,
	string TacticalName,
	float TacticalCooldown,
	string UltimateName,
	float UltimateCooldown,
	string ModelPath,
	string ArmsModelPath,
	string DefaultMaterialGroup = "default"
);

/// <summary>Playable Apex Legends roster with class roles, cooldowns, and mounted 3P + 1P arms models.</summary>
[Library]
public static class ApexLegendCatalog
{
	public const string DefaultArmsModel = "mdl/weapons/arms/pov_pilot_light_wraith.rmdl";

	public static readonly ApexLegendDef[] All =
	[
		// Skirmisher
		new( ApexLegendId.Wraith, "Wraith", ApexLegendClass.Skirmisher, new( 0.45f, 0.58f, 1f ),
			"Voices from the Void", "Into the Void", 18f, "Dimensional Rift", 90f,
			"mdl/humans/class/light/pilot_light_wraith.rmdl", "mdl/weapons/arms/pov_pilot_light_wraith.rmdl" ),
		new( ApexLegendId.Octane, "Octane", ApexLegendClass.Skirmisher, new( 0.30f, 0.96f, 0.42f ),
			"Swift Mend", "Stim", 2f, "Launch Pad", 50f,
			"mdl/Humans/class/medium/pilot_medium_stim.rmdl", "mdl/weapons/arms/pov_pilot_medium_stim.rmdl" ),
		new( ApexLegendId.Pathfinder, "Pathfinder", ApexLegendClass.Skirmisher, new( 0.25f, 0.80f, 1f ),
			"Insider Knowledge", "Grappling Hook", 14f, "Zipline Gun", 65f,
			"mdl/humans/class/heavy/pilot_heavy_pathfinder.rmdl", "mdl/weapons/arms/pov_pilot_heavy_pathfinder.rmdl" ),
		new( ApexLegendId.Horizon, "Horizon", ApexLegendClass.Skirmisher, new( 0.22f, 0.90f, 0.95f ),
			"Spacewalk", "Gravity Lift", 16f, "Black Hole", 95f,
			"mdl/Humans/class/medium/pilot_medium_nova_01.rmdl", "mdl/Weapons/arms/pov_pilot_medium_nova_base_01.rmdl" ),
		new( ApexLegendId.Mirage, "Mirage", ApexLegendClass.Skirmisher, new( 1f, 0.78f, 0.20f ),
			"Now You See Me", "Psyche Out", 12f, "Life of the Party", 55f,
			"mdl/Humans/class/medium/pilot_medium_holo.rmdl", "mdl/weapons/arms/pov_pilot_medium_holo.rmdl" ),
		new( ApexLegendId.Valkyrie, "Valkyrie", ApexLegendClass.Skirmisher, new( 1f, 0.52f, 0.20f ),
			"VTOL Jets", "Missile Swarm", 20f, "Skyward Dive", 85f,
			"mdl/Humans/class/medium/pilot_medium_valkyrie.rmdl", "mdl/Weapons/arms/pov_pilot_medium_valkyrie.rmdl" ),
		new( ApexLegendId.Revenant, "Revenant", ApexLegendClass.Skirmisher, new( 0.95f, 0.20f, 0.22f ),
			"Assassin's Instinct", "Shadow Pounce", 14f, "Forged Shadows", 90f,
			"mdl/humans/class/heavy/pilot_heavy_revenant_reborn.rmdl", "mdl/Weapons/arms/pov_pilot_heavy_revenant.rmdl" ),
		new( ApexLegendId.Alter, "Alter", ApexLegendClass.Skirmisher, new( 0.75f, 0.32f, 1f ),
			"Gift from the Rift", "Void Passage", 18f, "Void Nexus", 85f,
			"mdl/techart/mshop/characters/legends/alter/alter_base_w.rmdl", "mdl/techart/mshop/characters/legends/alter/alter_base_v.rmdl" ),
		new( ApexLegendId.Axle, "Axle", ApexLegendClass.Skirmisher, new( 1.0f, 0.36f, 0.14f ),
			"Drift", "Nitro Gate", 16f, "Kickstart", 75f,
			"mdl/techart/mshop/characters/legends/overdrive/overdrive_base_w.rmdl", "mdl/techart/mshop/characters/legends/overdrive/overdrive_base_v.rmdl" ),

		// Assault
		new( ApexLegendId.Bangalore, "Bangalore", ApexLegendClass.Assault, new( 0.92f, 0.42f, 0.22f ),
			"Double Time", "Smoke Launcher", 18f, "Rolling Thunder", 100f,
			"mdl/techart/mshop/characters/legends/bangalore/pilot_medium_bangalore.rmdl", "mdl/techart/mshop/characters/legends/bangalore/pov_pilot_medium_bangalore.rmdl" ),
		new( ApexLegendId.Fuse, "Fuse", ApexLegendClass.Assault, new( 1f, 0.55f, 0.16f ),
			"Grenadier", "Knuckle Cluster", 16f, "The Motherlode", 85f,
			"mdl/Humans/class/medium/pilot_medium_fuse.rmdl", "mdl/Weapons/arms/pov_pilot_medium_fuse.rmdl" ),
		new( ApexLegendId.Ash, "Ash", ApexLegendClass.Assault, new( 0.35f, 0.85f, 1f ),
			"Marked for Death", "Arc Snare", 16f, "Phase Breach", 75f,
			"mdl/techart/mshop/characters/legends/ash/ash_base_w.rmdl", "mdl/techart/mshop/characters/legends/ash/ash_base_v.rmdl" ),
		new( ApexLegendId.MadMaggie, "Mad Maggie", ApexLegendClass.Assault, new( 1f, 0.30f, 0.18f ),
			"Warlord's Ire", "Riot Drill", 15f, "Wrecking Ball", 70f,
			"mdl/techart/mshop/characters/legends/madmaggie/madmaggie_base_w.rmdl", "mdl/techart/mshop/characters/legends/madmaggie/madmaggie_base_v.rmdl" ),
		new( ApexLegendId.Ballistic, "Ballistic", ApexLegendClass.Assault, new( 0.92f, 0.76f, 0.38f ),
			"Sling", "Whistler", 16f, "Tempest", 80f,
			"mdl/techart/mshop/characters/legends/ballistic/ballistic_base_w.rmdl", "mdl/techart/mshop/characters/legends/ballistic/ballistic_base_v.rmdl" ),

		// Recon
		new( ApexLegendId.Bloodhound, "Bloodhound", ApexLegendClass.Recon, new( 1f, 0.32f, 0.14f ),
			"Tracker", "Eye of the Allfather", 16f, "Beast of the Hunt", 90f,
			"mdl/humans/class/medium/pilot_medium_bloodhound.rmdl", "mdl/Weapons/arms/pov_pilot_medium_bloodhound.rmdl" ),
		new( ApexLegendId.Crypto, "Crypto", ApexLegendClass.Recon, new( 0.30f, 0.95f, 0.55f ),
			"Neurolink", "Surveillance Drone", 16f, "Drone EMP", 90f,
			"mdl/humans/class/medium/pilot_medium_crypto.rmdl", "mdl/Weapons/arms/pov_pilot_medium_crypto.rmdl" ),
		new( ApexLegendId.Seer, "Seer", ApexLegendClass.Recon, new( 0.35f, 0.88f, 1f ),
			"Heart Seeker", "Focus of Attention", 18f, "Exhibit", 85f,
			"mdl/techart/mshop/characters/legends/seer/seer_base_w.rmdl", "mdl/techart/mshop/characters/legends/seer/seer_base_v.rmdl" ),
		new( ApexLegendId.Vantage, "Vantage", ApexLegendClass.Recon, new( 0.95f, 0.62f, 0.25f ),
			"Spotter's Lens", "Echo Relocation", 14f, "Sniper's Mark", 40f,
			"mdl/techart/mshop/characters/legends/vantage/vantage_base_w.rmdl", "mdl/techart/mshop/characters/legends/vantage/vantage_base_v.rmdl" ),
		new( ApexLegendId.Sparrow, "Sparrow", ApexLegendClass.Recon, new( 0.96f, 0.74f, 0.22f ),
			"Double Jump", "Tracker Dart", 16f, "Stinger Bolt", 70f,
			"mdl/techart/mshop/characters/legends/sparrow/sparrow_base_w.rmdl", "mdl/techart/mshop/characters/legends/sparrow/sparrow_base_v.rmdl" ),

		// Support
		new( ApexLegendId.Lifeline, "Lifeline", ApexLegendClass.Support, new( 0.25f, 0.95f, 0.85f ),
			"Combat Medic", "D.O.C. Heal Drone", 22f, "Care Package", 95f,
			"mdl/humans/class/light/pilot_light_lifeline.rmdl", "mdl/Weapons/arms/pov_pilot_light_support.rmdl" ),
		new( ApexLegendId.Gibraltar, "Gibraltar", ApexLegendClass.Support, new( 1f, 0.66f, 0.20f ),
			"Gun Shield", "Dome of Protection", 22f, "Defensive Bombardment", 110f,
			"mdl/humans/class/heavy/pilot_heavy_gibraltar.rmdl", "mdl/weapons/arms/pov_pilot_heavy_gibraltar.rmdl" ),
		new( ApexLegendId.Loba, "Loba", ApexLegendClass.Support, new( 0.85f, 0.38f, 1f ),
			"Eye for Quality", "Burglar's Best Friend", 18f, "Black Market Boutique", 75f,
			"mdl/humans/class/medium/pilot_medium_loba.rmdl", "mdl/Weapons/arms/pov_pilot_medium_loba.rmdl" ),
		new( ApexLegendId.Newcastle, "Newcastle", ApexLegendClass.Support, new( 0.28f, 0.72f, 1f ),
			"Retrieve the Wounded", "Mobile Shield", 15f, "Castle Wall", 85f,
			"mdl/techart/mshop/characters/legends/newcastle/newcastle_base_w.rmdl", "mdl/techart/mshop/characters/legends/newcastle/newcastle_base_v.rmdl" ),
		new( ApexLegendId.Conduit, "Conduit", ApexLegendClass.Support, new( 0.35f, 0.96f, 0.72f ),
			"Savior's Speed", "Radiant Transfer", 18f, "Energy Barricade", 90f,
			"mdl/techart/mshop/characters/legends/conduit/conduit_base_w.rmdl", "mdl/techart/mshop/characters/legends/conduit/conduit_base_v.rmdl" ),

		// Controller
		new( ApexLegendId.Caustic, "Caustic", ApexLegendClass.Controller, new( 0.68f, 0.95f, 0.18f ),
			"Nox Vision", "Nox Gas Trap", 14f, "Nox Gas Grenade", 85f,
			"mdl/humans/class/heavy/pilot_heavy_caustic.rmdl", "mdl/Weapons/arms/pov_pilot_heavy_caustic.rmdl" ),
		new( ApexLegendId.Wattson, "Wattson", ApexLegendClass.Controller, new( 0.32f, 0.84f, 1f ),
			"Spark of Genius", "Perimeter Security", 10f, "Interception Pylon", 80f,
			"mdl/humans/class/light/pilot_light_wattson.rmdl", "mdl/Weapons/arms/pov_pilot_light_wattson.rmdl" ),
		new( ApexLegendId.Rampart, "Rampart", ApexLegendClass.Controller, new( 1f, 0.36f, 0.66f ),
			"Modded Loader", "Amped Cover", 14f, "Mobile Minigun Sheila", 75f,
			"mdl/humans/class/medium/pilot_medium_rampart.rmdl", "mdl/Weapons/arms/pov_pilot_medium_rampart.rmdl" ),
		new( ApexLegendId.Catalyst, "Catalyst", ApexLegendClass.Controller, new( 0.56f, 0.38f, 0.95f ),
			"Barricade", "Piercing Spikes", 15f, "Dark Veil", 85f,
			"mdl/techart/mshop/characters/legends/catalyst/catalyst_base_w.rmdl", "mdl/techart/mshop/characters/legends/catalyst/catalyst_base_v.rmdl" ),

		// Special (Firing Range Color Dummies & Shadow Royale)
		new( ApexLegendId.Dummie, "Dummie (Grey)", ApexLegendClass.Special, new( 0.78f, 0.82f, 0.86f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "default" ),
		new( ApexLegendId.DummieRed, "Dummie (Red)", ApexLegendClass.Special, new( 0.94f, 0.24f, 0.22f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "Skin 1" ),
		new( ApexLegendId.DummieGreen, "Dummie (Green)", ApexLegendClass.Special, new( 0.26f, 0.86f, 0.36f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "Skin 2" ),
		new( ApexLegendId.DummieBlue, "Dummie (Blue)", ApexLegendClass.Special, new( 0.24f, 0.60f, 0.98f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "Skin 3" ),
		new( ApexLegendId.DummieBlack, "Dummie (Black)", ApexLegendClass.Special, new( 0.38f, 0.42f, 0.48f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "Skin 4" ),
		new( ApexLegendId.DummieYellow, "Dummie (Yellow)", ApexLegendClass.Special, new( 0.98f, 0.82f, 0.20f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "Skin 5" ),
		new( ApexLegendId.DummiePurple, "Dummie (Purple)", ApexLegendClass.Special, new( 0.70f, 0.34f, 0.96f ),
			"Firing Range Ready", "Loot Piñata", 14f, "Emergency Dance Party", 60f,
			"mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mdl/Weapons/arms/dummy_v20_base_v.rmdl", "Skin 6" ),
		new( ApexLegendId.Shadow, "Shadow", ApexLegendClass.Special, new( 0.92f, 0.14f, 0.20f ),
			"Shadow Runner", "Shadow Pounce", 8f, "Shadow Claws", 55f,
			"mdl/Humans/class/heavy/pilot_heavy_revenant_legacy.rmdl", "mdl/Weapons/arms/pov_pilot_heavy_revenant.rmdl", "Skin 1" ),
	];

	public static bool IsDummie( ApexLegendId id ) => id is ApexLegendId.Dummie
		or ApexLegendId.DummieRed or ApexLegendId.DummieGreen or ApexLegendId.DummieBlue
		or ApexLegendId.DummieBlack or ApexLegendId.DummieYellow or ApexLegendId.DummiePurple;

	private static readonly Dictionary<ApexLegendId, ApexLegendDef> _byId = All.ToDictionary( l => l.Id );

	public static ApexLegendDef Get( ApexLegendId id ) => _byId.TryGetValue( id, out var def ) ? def : All[0];

	public static ApexLegendDef FindByName( string name ) =>
		All.FirstOrDefault( l => l.Name.Equals( name, StringComparison.OrdinalIgnoreCase )
			|| l.Id.ToString().Equals( name, StringComparison.OrdinalIgnoreCase ) );

	private static readonly Dictionary<ApexLegendId, Texture> _portraitCache = new();
	private static readonly HashSet<ApexLegendId> _portraitTried = [];

	private static string[] PortraitKeyAliases( ApexLegendId id ) => id switch
	{
		ApexLegendId.MadMaggie => ["madmaggie", "maggie"],
		ApexLegendId.Horizon => ["horizon", "nova"],
		ApexLegendId.Mirage => ["mirage", "holo"],
		ApexLegendId.Octane => ["octane", "stim"],
		ApexLegendId.Valkyrie => ["valkyrie", "valk"],
		ApexLegendId.Axle => ["overdrive", "axle"],
		ApexLegendId.Shadow => ["shadow", "revenant_shadow", "revenant"],
		_ when IsDummie( id ) => ["dummie", "dummy"],
		_ => [id.ToString().ToLowerInvariant()],
	};

	/// <summary>Resolves the real Apex Legends UI portrait path in <c>ui.rpak</c> / <c>ui_lobby.rpak</c> for a Legend (if present).</summary>
	public static string ResolvePortraitPath( ApexLegendId id )
	{
		var assets = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
		if ( assets is null ) return null;
		var aliases = PortraitKeyAliases( id );
		string[] patterns =
		[
			"rui/menu/buttons/lobby_character_select/{0}",
			"rui/menu/character_select/lockstep/locked_portraits/locked_portrait_{0}",
			"rui/menu/buttons/character_unlock/character_unlock_{0}",
			"rui/menu/buttons/lobby_character_select/char_portrait_{0}",
			"rui/hud/character_portraits/char_portrait_{0}_square",
			"rui/hud/character_portraits/char_portrait_{0}",
		];
		foreach ( var pat in patterns )
		{
			foreach ( var k in aliases )
			{
				var c = string.Format( pat, k );
				if ( assets.LoadUiIcon( c ) is { IsValid: true } )
					return c;
			}
		}
		// Dynamic fallback: match discovered real portrait paths directly from ui.rpak / ui_lobby.rpak / common.rpak!
		var discovered = assets.GetDiscoveredPortraitPaths();
		string best = null;
		int bestScore = int.MinValue;
		foreach ( var path in discovered )
		{
			foreach ( var k in aliases )
			{
				if ( !path.Contains( k, StringComparison.OrdinalIgnoreCase ) ) continue;
				int score = 0;
				if ( path.Contains( "lobby_character_select/", StringComparison.OrdinalIgnoreCase ) ) score += 90;
				if ( path.Contains( "locked_portraits/", StringComparison.OrdinalIgnoreCase ) ) score += 70;
				if ( path.Contains( "character_portraits", StringComparison.OrdinalIgnoreCase ) ) score += 60;
				if ( path.Contains( "character_select", StringComparison.OrdinalIgnoreCase ) ) score += 50;
				if ( path.Contains( "portrait", StringComparison.OrdinalIgnoreCase ) ) score += 40;
				if ( path.EndsWith( "_bg", StringComparison.OrdinalIgnoreCase ) || path.Contains( "background", StringComparison.OrdinalIgnoreCase ) || path.Contains( "mask", StringComparison.OrdinalIgnoreCase ) || path.Contains( "frame", StringComparison.OrdinalIgnoreCase ) ) score -= 120;
				if ( path.Contains( "skin", StringComparison.OrdinalIgnoreCase ) || path.Contains( "lgnd", StringComparison.OrdinalIgnoreCase ) ) score -= 40;
				if ( score > bestScore )
				{
					bestScore = score;
					best = path;
				}
			}
		}
		return best;
	}

	/// <summary>Returns all discovered character portrait RUI paths (for diagnostics / verification).</summary>
	public static IReadOnlyList<string> GetDiscoveredPortraitPaths() =>
		(Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.GetDiscoveredPortraitPaths() ?? [];

	/// <summary>Loads &amp; caches the official Apex Legends UI portrait texture for a Legend, auto-centered on its opaque silhouette.</summary>
	public static Texture LoadPortraitTexture( ApexLegendId id )
	{
		if ( _portraitCache.TryGetValue( id, out var cached ) && cached.IsValid() )
			return cached;
		if ( _portraitTried.Contains( id ) )
			return null;
		var assets = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
		if ( assets is null ) return null;
		_portraitTried.Add( id );
		var path = ResolvePortraitPath( id );
		if ( string.IsNullOrEmpty( path ) ) return null;
		var tex = assets.LoadUiIcon( path );
		if ( tex is { IsValid: true } )
		{
			var tint = PortraitTint( id );
			var centered = CenterPortraitTexture( tex, $"respawn/r5/ui/portrait_centered_{id.ToString().ToLowerInvariant()}.vtex", tint ) ?? tex;
			_portraitCache[id] = centered;
			return centered;
		}
		return null;
	}

	private static Color PortraitTint( ApexLegendId id ) => id switch
	{
		ApexLegendId.DummieRed => new Color( 1.00f, 0.34f, 0.30f ),
		ApexLegendId.DummieGreen => new Color( 0.36f, 0.96f, 0.44f ),
		ApexLegendId.DummieBlue => new Color( 0.34f, 0.66f, 1.00f ),
		ApexLegendId.DummieBlack => new Color( 0.36f, 0.38f, 0.44f ),
		ApexLegendId.DummieYellow => new Color( 1.00f, 0.90f, 0.32f ),
		ApexLegendId.DummiePurple => new Color( 0.78f, 0.44f, 1.00f ),
		ApexLegendId.Shadow => new Color( 0.85f, 0.28f, 0.32f ),
		_ => Color.White,
	};

	private static Texture CenterPortraitTexture( Texture src, string name, Color tint )
	{
		int w = src.Width, h = src.Height;
		if ( w < 32 || h < 32 ) return src;
		try
		{
			var px = src.GetPixels();
			if ( px is null || px.Length < w * h ) return src;

			int minX = w, maxX = -1, minY = h, maxY = -1;
			for ( int y = 0; y < h; y++ )
			{
				int row = y * w;
				for ( int x = 0; x < w; x++ )
				{
					if ( px[row + x].a > 24 )
					{
						if ( x < minX ) minX = x;
						if ( x > maxX ) maxX = x;
						if ( y < minY ) minY = y;
						if ( y > maxY ) maxY = y;
					}
				}
			}
			if ( maxX <= minX || maxY <= minY ) return src;

			int bw = maxX - minX + 1;
			int bh = maxY - minY + 1;
			// Tightly frame the portrait silhouette with a small 4% margin so every Legend fills its card cleanly & centered.
			int pad = Math.Max( 4, Math.Max( bw, bh ) / 24 );
			int outW = bw + pad * 2;
			int outH = bh + pad * 2;
			int srcX0 = minX - pad;
			int srcY0 = minY - pad;

			var tinted = tint.r < 0.999f || tint.g < 0.999f || tint.b < 0.999f;
			var outRgba = new byte[outW * outH * 4];
			for ( int y = 0; y < outH; y++ )
			{
				int sy = srcY0 + y;
				if ( sy < 0 || sy >= h ) continue;
				int srcRow = sy * w;
				int dstRow = y * outW;
				for ( int x = 0; x < outW; x++ )
				{
					int sx = srcX0 + x;
					if ( sx < 0 || sx >= w ) continue;
					var c = px[srcRow + sx];
					int di = (dstRow + x) * 4;
					if ( tinted )
					{
						outRgba[di] = (byte)Math.Clamp( (int)(c.r * tint.r), 0, 255 );
						outRgba[di + 1] = (byte)Math.Clamp( (int)(c.g * tint.g), 0, 255 );
						outRgba[di + 2] = (byte)Math.Clamp( (int)(c.b * tint.b), 0, 255 );
					}
					else
					{
						outRgba[di] = c.r;
						outRgba[di + 1] = c.g;
						outRgba[di + 2] = c.b;
					}
					outRgba[di + 3] = c.a;
				}
			}

			return Texture.Create( outW, outH )
				.WithName( name )
				.WithData( outRgba )
				.WithMips()
				.Finish();
		}
		catch
		{
			return src;
		}
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Entities()
	{
		yield return new( "r5", EntityKind.Building, "r5_legend_terminal", "Apex Legend Selector Terminal",
			"mdl/props/crafting_replicator/crafting_replicator.rmdl", null )
		{
			Description = "Press E to open the Apex Legends Character Selector (or press 0 anytime)",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 44 );
				col.Scale = new Vector3( 52, 52, 88 );
				p.Root.AddComponent<ApexLegendTerminal>();
			}
		};
	}
}

[Title( "Apex Legend Selector Terminal" ), Category( "Respawn" )]
public sealed class ApexLegendTerminal : Component, Component.IPressable
{
	bool IPressable.CanPress( IPressable.Event e ) => true;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Open Legend Selector", "person", null );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() ) return false;
		ApexPlayerSystems.EnsureForPlayer( player );
		ApexMenuComponent.OpenForPlayer( player, initialTab: "legends" );
		ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.65f );
		return true;
	}
}

/// <summary>
/// Controls the player's selected Apex Legend, Tactical (`V` / `8`), Ultimate (`9`), Passives
/// (Gibraltar Gun Shield, Bloodhound/Crypto/Seer Scans, Loba Loot Vision, etc.), and in-world abilities.
/// </summary>
[Title( "Apex Legends Ability Controller" ), Category( "Respawn" )]
public sealed class ApexLegendController : Component
{
	public static ApexLegendId LocalActiveLegend { get; private set; } = ApexLegendId.Wraith;

	public ApexLegendId ActiveLegend { get; private set; } = ApexLegendId.Wraith;
	public ApexLegendDef Def => ApexLegendCatalog.Get( ActiveLegend );

	public float TacticalCooldownRemaining { get; private set; }
	public float TacticalFraction => Def.TacticalCooldown > 0f
		? Math.Clamp( 1f - TacticalCooldownRemaining / Def.TacticalCooldown, 0f, 1f ) : 1f;
	public bool TacticalReady => TacticalCooldownRemaining <= 0.01f;

	public float UltimateCharge { get; private set; } = 1.0f; // Starts ready so players can test immediately!
	public bool UltimateReady => UltimateCharge >= 0.999f;

	// Legend picker overlay state
	public bool PickerOpen { get; set; }
	public int PickerIndex { get; set; }

	// Active timed states
	public bool IsPhasing => _phaseUntil > 0f;
	public bool IsBeastOfTheHunt => _beastUntil > 0f;
	public bool IsScanActive => _scanUntil > 0f || _beastUntil > 0f;
	public Vector3 ScanOrigin { get; private set; }
	public float ScanRange { get; private set; } = 2200f;

	private PlayerController _player;
	private TimeUntil _phaseUntil;
	private TimeUntil _beastUntil;
	private TimeUntil _scanUntil;
	private GameObject _lastFenceNode;
	private GameObject _alterNexus;
	private GameObject _wraithPortalStart;

	protected override void OnStart()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
	}

	public void SelectLegend( ApexLegendId id )
	{
		ActiveLegend = id;
		if ( !_player.IsValid() || !_player.IsProxy )
			LocalActiveLegend = id;
		PickerIndex = Array.FindIndex( ApexLegendCatalog.All, l => l.Id == id );
		TacticalCooldownRemaining = 0f;
		UltimateCharge = 1.0f;
		PickerOpen = false;
		var d = Def;
		(Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.SetActiveLegendModel( d.ModelPath );
		SyncViewModelArms();
		var body = Components.Get<ApexLegendBody>();
		body?.SetLegendModel( d.ModelPath );
		body?.ApplyMaterialGroup( d.DefaultMaterialGroup );
		ApexMenuComponent.ShowGlobalToast( $"LEGEND SELECTED: {d.Name.ToUpperInvariant()} ({d.Class})" );
		ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", GameObject, world: false, volume: 0.85f );
	}

	/// <summary>Updates every Apex viewmodel on the local client to use the selected Legend's 1P arms.</summary>
	public void SyncViewModelArms()
	{
		if ( !Scene.IsValid() || (_player.IsValid() && _player.IsProxy) ) return;
		var d = Def;
		foreach ( var vm in Scene.GetAllComponents<ApexViewModel>() )
		{
			if ( vm.IsValid() )
				vm.SetArmsModel( d.ArmsModelPath, d.DefaultMaterialGroup );
		}
	}

	public void AddUltimateCharge( float delta )
	{
		var mult = ActiveLegend == ApexLegendId.Wattson ? 3.0f : 1.0f; // Wattson passive: Ult Accelerant = 100%!
		UltimateCharge = Math.Clamp( UltimateCharge + delta * mult, 0f, 1f );
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || _player.IsProxy )
			return;

		var dt = Time.Delta;

		// Tick Tactical cooldown & passive Ultimate charge
		var tacRate = IsBeastOfTheHunt && ActiveLegend == ApexLegendId.Bloodhound ? 3.0f : 1.0f;
		if ( TacticalCooldownRemaining > 0f )
			TacticalCooldownRemaining = MathF.Max( 0f, TacticalCooldownRemaining - dt * tacRate );

		if ( UltimateCharge < 1f && Def.UltimateCooldown > 0f )
			UltimateCharge = MathF.Min( 1f, UltimateCharge + dt / Def.UltimateCooldown );

		// Q-menu Apex Legends tab handles Legends, Weapons, Attachments, Entities & Options.
		if ( ApexMenuComponent.IsAnyOpen )
			return;

		// Tactical trigger: V ("voice") or 8 ("slot8")
		if ( Input.Pressed( "voice" ) || Input.Pressed( "slot8" ) )
			TryUseTactical();

		// Ultimate trigger: 9 ("slot9")
		if ( Input.Pressed( "slot9" ) )
			TryUseUltimate();
	}

	private SceneTraceResult AimTrace( float range = 3600f )
	{
		var eye = _player.EyeTransform;
		return Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * range )
			.IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger" ).Run();
	}

	public bool TryUseTactical()
	{
		if ( !TacticalReady || !_player.IsValid() ) return false;

		var eye = _player.EyeTransform;
		var hit = AimTrace( 2600f );
		var placed = hit.Hit ? hit.EndPosition : _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 140f;

		switch ( ActiveLegend )
		{
			case ApexLegendId.Wraith:
				_phaseUntil = 4.0f;
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + Vector3.Up * 36f, new Color( 0.45f, 0.65f, 1f ), 90f, 0.35f );
				break;

			case ApexLegendId.Octane:
				ApexEffects.SpawnImpact( Scene, eye.Position + eye.Forward * 24f, -eye.Forward, ApexAmmoTheme.Energy );
				break;

			case ApexLegendId.Pathfinder:
			{
				var gHit = AimTrace( 1150f );
				if ( !gHit.Hit )
				{
					ApexMenuComponent.ShowGlobalToast( "GRAPPLE OUT OF RANGE" );
					return false;
				}
				var pull = (gHit.EndPosition - _player.WorldPosition).Normal * 780f + Vector3.Up * 220f;
				ApexGravityCannon.LaunchPlayer( _player, pull, liftOffset: 10f );
				ApexEffects.SpawnTracer( Scene, eye.Position, gHit.EndPosition, ApexAmmoTheme.Energy );
				break;
			}

			case ApexLegendId.Horizon:
				SpawnGravityLift( placed );
				break;

			case ApexLegendId.Mirage:
				SpawnHoloDecoy( _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 42f, eye.Forward.WithZ( 0 ).Normal );
				break;

			case ApexLegendId.Valkyrie:
				SpawnBarrage( hit.Hit ? hit.EndPosition : eye.Position + eye.Forward * 900f, count: 12, spread: 190f, dmg: 25f, delay: 0.75f, color: new Color( 1f, 0.52f, 0.16f ) );
				break;

			case ApexLegendId.Revenant:
			case ApexLegendId.Shadow:
				ApexGravityCannon.LaunchPlayer( _player, eye.Forward * (ActiveLegend == ApexLegendId.Shadow ? 860f : 740f) + Vector3.Up * 330f, liftOffset: 10f );
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + Vector3.Up * 32f, new Color( 0.95f, 0.18f, 0.18f ), 100f, 0.3f );
				break;

			case ApexLegendId.Axle:
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 64f + Vector3.Up * 36f, Def.Accent, 140f, 0.4f );
				break;

			case ApexLegendId.Sparrow:
				_scanUntil = 8.0f;
				ScanOrigin = hit.Hit ? hit.EndPosition : eye.Position + eye.Forward * 900f;
				ScanRange = 1200f;
				ApexEffects.SpawnTracer( Scene, eye.Position, ScanOrigin, ApexAmmoTheme.Arrows );
				ApexEffects.SpawnExplosion( Scene, ScanOrigin, Def.Accent, 160f, 0.4f );
				break;

			case var id when ApexLegendCatalog.IsDummie( id ):
			{
				var dropPos = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 72f + Vector3.Up * 24f;
				ApexLoot.SpawnTieredLoot( Scene, dropPos, Rotation.Identity, ApexLootRarity.Rare );
				ApexEffects.SpawnExplosion( Scene, dropPos, Def.Accent, 90f, 0.3f );
				break;
			}

			case ApexLegendId.Alter:
			{
				var wHit = AimTrace( 420f );
				if ( wHit.Hit )
				{
					var through = wHit.EndPosition + eye.Forward * 95f;
					_player.WorldPosition = through;
					ApexEffects.SpawnExplosion( Scene, through + Vector3.Up * 36f, new Color( 0.75f, 0.32f, 1f ), 110f, 0.35f );
				}
				break;
			}

			case ApexLegendId.Bangalore:
			{
				var right = eye.Right.WithZ( 0 ).Normal;
				var target = hit.Hit ? hit.EndPosition : eye.Position + eye.Forward * 750f;
				for ( var i = -1; i <= 1; i++ )
					ApexEffects.SpawnSmokeCloud( Scene, target + right * (i * 115f), new Color( 0.72f, 0.76f, 0.80f ), 190f, 12f );
				break;
			}

			case ApexLegendId.Fuse:
				SpawnBarrage( hit.Hit ? hit.EndPosition : eye.Position + eye.Forward * 900f, count: 6, spread: 95f, dmg: 22f, delay: 0.35f, color: new Color( 1f, 0.55f, 0.14f ) );
				break;

			case ApexLegendId.Ash:
				SpawnArcSnare( hit.Hit ? hit.EndPosition : eye.Position + eye.Forward * 700f );
				break;

			case ApexLegendId.MadMaggie:
			{
				var drillPos = hit.Hit ? hit.EndPosition + eye.Forward * 48f : eye.Position + eye.Forward * 500f;
				for ( var i = 0; i < 3; i++ )
				{
					var flame = new GameObject( Scene, true, "r5_riot_drill" );
					flame.WorldPosition = drillPos + eye.Forward * (i * 42f);
					flame.AddComponent<ApexThermiteFlame>().Attacker = _player.GameObject;
				}
				break;
			}

			case ApexLegendId.Ballistic:
				ApexEffects.SpawnTracer( Scene, eye.Position, hit.EndPosition, ApexAmmoTheme.Sniper );
				if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } d )
					d.OnDamage( new DamageInfo( 25f, _player.GameObject, GameObject ) { Position = hit.EndPosition } );
				break;

			case ApexLegendId.Bloodhound:
			case ApexLegendId.Crypto:
			case ApexLegendId.Seer:
				_scanUntil = 7.0f;
				ScanOrigin = _player.WorldPosition;
				ScanRange = ActiveLegend == ApexLegendId.Bloodhound ? 2400f : 1800f;
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + Vector3.Up * 44f, Def.Accent, 260f, 0.45f );
				if ( ActiveLegend == ApexLegendId.Seer && hit.Hit && hit.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } seerTarget )
					seerTarget.OnDamage( new DamageInfo( 15f, _player.GameObject, GameObject ) { Position = hit.EndPosition } );
				break;

			case ApexLegendId.Vantage:
				ApexGravityCannon.LaunchPlayer( _player, eye.Forward * 640f + Vector3.Up * 430f, liftOffset: 10f );
				break;

			case ApexLegendId.Lifeline:
			{
				var pos = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 64f + Vector3.Up * 36f;
				var drone = new GameObject( Scene, false, "r5_lifeline_drone" );
				drone.WorldPosition = pos;
				var r = drone.AddComponent<SkinnedModelRenderer>();
				var m = drone.AddComponent<MountedModel>();
				m.MountName = "r5";
				m.ModelPath = "mdl/props/lifeline_drone/lifeline_drone.rmdl";
				m.Renderer = r;
				drone.AddComponent<ApexHealDrone>();
				drone.Enabled = true;
				break;
			}

			case ApexLegendId.Gibraltar:
				SpawnDomeShield( _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 80f );
				break;

			case ApexLegendId.Loba:
			{
				var tp = hit.Hit ? hit.EndPosition + hit.Normal * 24f : _player.WorldPosition + eye.Forward * 850f;
				ApexEffects.SpawnTracer( Scene, eye.Position, tp, ApexAmmoTheme.Energy );
				_player.WorldPosition = tp;
				ApexEffects.SpawnExplosion( Scene, tp + Vector3.Up * 32f, new Color( 0.4f, 0.85f, 1f ), 120f, 0.35f );
				break;
			}

			case ApexLegendId.Newcastle:
			case ApexLegendId.Rampart:
			{
				var pos = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 85f;
				var gTr = Scene.Trace.Ray( pos + Vector3.Up * 48f, pos - Vector3.Up * 120f ).IgnoreGameObjectHierarchy( _player.GameObject.Root ).WithoutTags( "trigger" ).Run();
				if ( gTr.Hit ) pos = gTr.HitPosition;
				var wall = new GameObject( Scene, false, "r5_amped_cover" );
				wall.WorldPosition = pos;
				wall.WorldRotation = Rotation.LookAt( eye.Forward.WithZ( 0 ).Normal );
				var r = wall.AddComponent<SkinnedModelRenderer>();
				var m = wall.AddComponent<MountedModel>();
				m.MountName = "r5";
				m.ModelPath = "mdl/props/rampart_cover_wall/rampart_cover_wall.rmdl";
				m.Renderer = r;
				var c = wall.AddComponent<BoxCollider>();
				c.Center = new Vector3( 0, 0, 22 );
				c.Scale = new Vector3( 16, 108, 44 );
				wall.AddComponent<ApexAmpedCover>();
				wall.Enabled = true;
				break;
			}

			case ApexLegendId.Conduit:
				ApexEffects.SpawnShieldCrack( Scene, _player.WorldPosition + Vector3.Up * 42f, new Color( 0.32f, 0.96f, 0.72f ) );
				break;

			case ApexLegendId.Caustic:
			{
				var pos = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 76f;
				var trap = new GameObject( Scene, false, "r5_caustic_trap" );
				trap.WorldPosition = pos;
				var r = trap.AddComponent<SkinnedModelRenderer>();
				var m = trap.AddComponent<MountedModel>();
				m.MountName = "r5";
				m.ModelPath = "mdl/props/caustic_gas_tank/caustic_gas_tank.rmdl";
				m.Renderer = r;
				var c = trap.AddComponent<BoxCollider>();
				c.Center = new Vector3( 0, 0, 18 );
				c.Scale = new Vector3( 26, 26, 36 );
				trap.AddComponent<ApexCausticTrap>();
				trap.Enabled = true;
				break;
			}

			case ApexLegendId.Wattson:
				SpawnElectricFenceNode( _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 96f );
				break;

			case ApexLegendId.Catalyst:
			{
				var pos = hit.Hit ? hit.EndPosition : _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 180f;
				var spike = new GameObject( Scene, true, "r5_catalyst_spikes" );
				spike.WorldPosition = pos;
				var f = spike.AddComponent<ApexThermiteFlame>();
				f.Attacker = _player.GameObject;
				break;
			}
		}

		TacticalCooldownRemaining = Def.TacticalCooldown;
		ApexMenuComponent.ShowGlobalToast( $"{Def.TacticalName.ToUpperInvariant()}!" );
		ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.75f );
		return true;
	}

	public bool TryUseUltimate()
	{
		if ( !UltimateReady || !_player.IsValid() ) return false;

		var eye = _player.EyeTransform;
		var hit = AimTrace( 3400f );
		var target = hit.Hit ? hit.EndPosition : _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 500f;

		switch ( ActiveLegend )
		{
			case ApexLegendId.Wraith:
			{
				var startPos = _player.WorldPosition + Vector3.Up * 36f;
				var endPos = (hit.Hit && hit.Distance < 1800f ? hit.EndPosition : _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 750f) + Vector3.Up * 36f;
				SpawnPortalPair( startPos, endPos );
				break;
			}

			case ApexLegendId.Octane:
			{
				var pad = new GameObject( Scene, false, "r5_jump_pad" );
				pad.WorldPosition = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 88f;
				var r = pad.AddComponent<SkinnedModelRenderer>();
				var m = pad.AddComponent<MountedModel>();
				m.MountName = "r5";
				m.ModelPath = "mdl/props/octane_jump_pad/octane_jump_pad.rmdl";
				m.Renderer = r;
				var c = pad.AddComponent<BoxCollider>();
				c.Center = new Vector3( 0, 0, 6 );
				c.Scale = new Vector3( 46, 46, 12 );
				pad.AddComponent<ApexJumpPad>();
				pad.Enabled = true;
				break;
			}

			case ApexLegendId.Pathfinder:
			{
				if ( !hit.Hit ) { ApexMenuComponent.ShowGlobalToast( "AIM AT A SURFACE TO FIRE ZIPLINE" ); return false; }
				var start = _player.WorldPosition + Vector3.Up * 44f;
				var end = hit.EndPosition + Vector3.Up * 44f;
				var zip = Scene.GetAllComponents<ApexZiplineNetwork>().FirstOrDefault()
					?? new GameObject( Scene, true, "r5_ziplines" ).AddComponent<ApexZiplineNetwork>();
				zip.Lines.Add( new ApexZiplineNetwork.LineData { Points = [start, end], SpeedScale = 1.15f, AutoDetachDistance = 96f } );
				ApexEffects.SpawnTracer( Scene, start, end, ApexAmmoTheme.Energy );
				break;
			}

			case ApexLegendId.Horizon:
				SpawnBlackHole( target );
				break;

			case ApexLegendId.Mirage:
			{
				for ( var i = 0; i < 6; i++ )
				{
					var ang = i * (MathF.PI * 2f / 6f);
					var dir = new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f );
					SpawnHoloDecoy( _player.WorldPosition + dir * 48f, dir );
				}
				break;
			}

			case ApexLegendId.Valkyrie:
				ApexGravityCannon.LaunchPlayer( _player, eye.Forward.WithZ( 0 ).Normal * 460f + Vector3.Up * 1150f, liftOffset: 12f );
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition, new Color( 1f, 0.55f, 0.16f ), 180f, 0.5f );
				break;

			case ApexLegendId.Revenant:
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + Vector3.Up * 36f, new Color( 0.95f, 0.16f, 0.16f ), 140f, 0.4f );
				break;

			case ApexLegendId.Alter:
				if ( _alterNexus.IsValid() )
				{
					_player.WorldPosition = _alterNexus.WorldPosition + Vector3.Up * 12f;
					ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + Vector3.Up * 36f, Def.Accent, 140f, 0.4f );
					_alterNexus.Destroy();
					_alterNexus = null;
				}
				else
				{
					_alterNexus = new GameObject( Scene, true, "r5_void_nexus" );
					_alterNexus.WorldPosition = _player.WorldPosition;
					var l = _alterNexus.AddComponent<PointLight>();
					l.LightColor = Def.Accent * 4f;
					l.Radius = 120f;
					ApexMenuComponent.ShowGlobalToast( "VOID NEXUS PLACED (PRESS 9 TO RECALL)" );
					return true; // Keep Ult ready for recall!
				}
				break;

			case ApexLegendId.Bangalore:
			case ApexLegendId.Gibraltar:
				SpawnBarrage( target, count: 14, spread: 380f, dmg: 45f, delay: ActiveLegend == ApexLegendId.Bangalore ? 2.4f : 1.1f, color: new Color( 1f, 0.42f, 0.12f ) );
				break;

			case ApexLegendId.Fuse:
			{
				for ( var i = 0; i < 14; i++ )
				{
					var ang = i * (MathF.PI * 2f / 14f);
					var fPos = target + new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f ) * 165f;
					var fire = new GameObject( Scene, true, "r5_motherlode_flame" );
					fire.WorldPosition = fPos;
					fire.AddComponent<ApexThermiteFlame>().Attacker = _player.GameObject;
				}
				ApexEffects.SpawnExplosion( Scene, target, new Color( 1f, 0.45f, 0.1f ), 240f, 0.45f );
				break;
			}

			case ApexLegendId.Ash:
			{
				var dest = (hit.Hit && hit.Distance < 1800f ? hit.EndPosition + hit.Normal * 24f : _player.WorldPosition + eye.Forward * 1200f);
				ApexEffects.SpawnTracer( Scene, _player.WorldPosition + Vector3.Up * 36f, dest, ApexAmmoTheme.Energy );
				_player.WorldPosition = dest;
				ApexEffects.SpawnExplosion( Scene, dest + Vector3.Up * 36f, new Color( 0.35f, 0.85f, 1f ), 150f, 0.4f );
				break;
			}

			case ApexLegendId.MadMaggie:
				SpawnBarrage( target, count: 3, spread: 80f, dmg: 55f, delay: 0.45f, color: new Color( 1f, 0.3f, 0.15f ) );
				break;

			case ApexLegendId.Ballistic:
				foreach ( var w in _player.GetComponentsInChildren<BaseCombatWeapon>( true ) )
					if ( w.PrimaryClipSize > 0 ) w.Clip1 = w.PrimaryClipSize;
				break;

			case ApexLegendId.Bloodhound:
				_beastUntil = 25f;
				_scanUntil = 25f;
				ScanOrigin = _player.WorldPosition;
				ScanRange = 3000f;
				break;

			case ApexLegendId.Crypto:
				ApexEffects.SpawnExplosion( Scene, _player.WorldPosition + Vector3.Up * 44f, new Color( 0.25f, 0.85f, 1f ), 850f, 0.65f );
				foreach ( var go in Scene.FindInPhysics( new Sphere( _player.WorldPosition, 850f ) ) )
				{
					if ( go == _player.GameObject ) continue;
					if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmg )
						dmg.OnDamage( new DamageInfo( 50f, _player.GameObject, GameObject ) { Position = go.WorldPosition } );
				}
				break;

			case ApexLegendId.Seer:
				_scanUntil = 20f;
				ScanOrigin = target;
				ScanRange = 850f;
				ApexEffects.SpawnExplosion( Scene, target + Vector3.Up * 40f, new Color( 0.35f, 0.88f, 1f ), 320f, 0.6f );
				break;

			case ApexLegendId.Vantage:
				ApexEffects.SpawnTracer( Scene, eye.Position, hit.EndPosition, ApexAmmoTheme.Sniper );
				if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } vTarget )
				{
					vTarget.OnDamage( new DamageInfo( 75f, _player.GameObject, GameObject ) { Position = hit.EndPosition } );
				}
				break;

			case ApexLegendId.Lifeline:
			{
				var dropPos = hit.Hit && hit.Distance < 1200f ? hit.EndPosition : _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 220f;
				var gTr = Scene.Trace.Ray( dropPos + Vector3.Up * 64f, dropPos - Vector3.Up * 200f ).IgnoreGameObjectHierarchy( _player.GameObject.Root ).WithoutTags( "trigger" ).Run();
				if ( gTr.Hit ) dropPos = gTr.HitPosition;
				ApexLootContainer.CallCarePackageFromSky( Scene, dropPos, Rotation.LookAt( -eye.Forward.WithZ( 0 ).Normal ), isLifeline: true );
				break;
			}

			case ApexLegendId.Loba:
			{
				var dropBase = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 75f + Vector3.Up * 18f;
				ApexLoot.SpawnTieredLoot( Scene, dropBase - eye.Right * 28f, Rotation.Identity, ApexLootRarity.Epic );
				ApexLoot.SpawnTieredLoot( Scene, dropBase + eye.Right * 28f, Rotation.Identity, ApexLootRarity.Legendary );
				ApexEffects.SpawnExplosion( Scene, dropBase, Def.Accent, 140f, 0.4f );
				break;
			}

			case ApexLegendId.Newcastle:
			{
				if ( _player.Body.IsValid() )
					_player.Body.Velocity = eye.Forward.WithZ( 0 ).Normal * 580f + Vector3.Up * 380f;
				var wallPos = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 140f;
				for ( var i = -1; i <= 1; i++ )
				{
					var seg = new GameObject( Scene, false, "r5_castle_wall" );
					seg.WorldPosition = wallPos + eye.Right.WithZ( 0 ).Normal * (i * 96f);
					seg.WorldRotation = Rotation.LookAt( eye.Forward.WithZ( 0 ).Normal );
					var r = seg.AddComponent<SkinnedModelRenderer>();
					var m = seg.AddComponent<MountedModel>();
					m.MountName = "r5";
					m.ModelPath = "mdl/props/rampart_cover_wall/rampart_cover_wall.rmdl";
					m.Renderer = r;
					var c = seg.AddComponent<BoxCollider>();
					c.Center = new Vector3( 0, 0, 36 );
					c.Scale = new Vector3( 16, 108, 72 );
					seg.Enabled = true;
				}
				break;
			}

			case ApexLegendId.Conduit:
			{
				for ( var i = -2; i <= 2; i++ )
				{
					var p = _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 160f + eye.Right.WithZ( 0 ).Normal * (i * 85f);
					var f = new GameObject( Scene, true, "r5_energy_barricade" );
					f.WorldPosition = p;
					f.AddComponent<ApexThermiteFlame>().Attacker = _player.GameObject;
				}
				break;
			}

			case ApexLegendId.Caustic:
				ApexEffects.SpawnSmokeCloud( Scene, target, new Color( 0.55f, 0.92f, 0.18f ), 260f, 14f );
				for ( var i = 0; i < 4; i++ )
				{
					var ang = i * (MathF.PI * 0.5f);
					var gas = new GameObject( Scene, true, "r5_nox_ult" );
					gas.WorldPosition = target + new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f ) * 90f;
					gas.AddComponent<ApexCausticTrap>();
				}
				break;

			case ApexLegendId.Wattson:
				SpawnInterceptionPylon( _player.WorldPosition + eye.Forward.WithZ( 0 ).Normal * 84f );
				break;

			case ApexLegendId.Rampart:
			{
				var prefab = GameObject.GetPrefab( "mount://r5/entities/weapons/mp_weapon_sheila.prefab" );
				if ( prefab.IsValid() )
				{
					var sheila = prefab.Clone( new CloneConfig { Transform = new Transform( _player.WorldPosition + Vector3.Up * 36f ), StartEnabled = true } );
					sheila.NetworkSpawn();
				}
				break;
			}

			case ApexLegendId.Catalyst:
			{
				var dir = eye.Forward.WithZ( 0 ).Normal;
				for ( var i = 1; i <= 5; i++ )
					ApexEffects.SpawnSmokeCloud( Scene, _player.WorldPosition + dir * (i * 95f), new Color( 0.16f, 0.08f, 0.24f ), 175f, 16f );
				break;
			}

			case ApexLegendId.Sparrow:
			{
				var prefab = GameObject.GetPrefab( "mount://r5/entities/weapons/mp_weapon_charge_gauntlet_alt_mode.prefab" );
				if ( prefab.IsValid() )
				{
					var bow = prefab.Clone( new CloneConfig { Transform = new Transform( _player.WorldPosition + Vector3.Up * 36f ), StartEnabled = true } );
					bow.NetworkSpawn();
				}
				break;
			}

			case ApexLegendId.Axle:
				SpawnBarrage( target, count: 4, spread: 95f, dmg: 45f, delay: 0.35f, color: Def.Accent );
				break;

			case var id when ApexLegendCatalog.IsDummie( id ):
			{
				for ( var i = 0; i < 5; i++ )
				{
					var ang = i * (MathF.PI * 2f / 5f);
					var dir = new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f );
					SpawnHoloDecoy( _player.WorldPosition + dir * 56f, dir );
				}
				break;
			}

			case ApexLegendId.Shadow:
			{
				var claws = GameObject.GetPrefab( "mount://r5/entities/weapons/r5_melee_shadow_claws.prefab" );
				if ( claws.IsValid() )
				{
					var cgo = claws.Clone( new CloneConfig { Transform = new Transform( _player.WorldPosition + Vector3.Up * 36f ), StartEnabled = true } );
					cgo.NetworkSpawn();
				}
				break;
			}
		}

		UltimateCharge = 0f;
		ApexMenuComponent.ShowGlobalToast( $"{Def.UltimateName.ToUpperInvariant()} DEPLOYED!" );
		ApexMilesPlayer.Play( "JumpPad_Explo", GameObject, world: false, volume: 0.7f );
		return true;
	}

	private void SpawnGravityLift( Vector3 pos )
	{
		var go = new GameObject( Scene, true, "r5_gravity_lift" );
		go.WorldPosition = pos;
		go.AddComponent<ApexGravityLift>();
	}

	private void SpawnBlackHole( Vector3 pos )
	{
		var go = new GameObject( Scene, true, "r5_black_hole" );
		go.WorldPosition = pos + Vector3.Up * 36f;
		go.AddComponent<ApexBlackHole>().Attacker = _player.GameObject;
	}

	private void SpawnDomeShield( Vector3 pos )
	{
		var go = new GameObject( Scene, true, "r5_dome_shield" );
		go.WorldPosition = pos;
		go.AddComponent<ApexDomeShield>();
	}

	private void SpawnHoloDecoy( Vector3 pos, Vector3 dir )
	{
		var go = new GameObject( Scene, false, "r5_mirage_decoy" );
		go.WorldPosition = pos;
		go.WorldRotation = Rotation.LookAt( dir );
		var r = go.AddComponent<SkinnedModelRenderer>();
		var m = go.AddComponent<MountedModel>();
		m.MountName = "r5";
		m.ModelPath = "mdl/humans/class/medium/pilot_medium_holo.rmdl";
		m.Renderer = r;
		var d = go.AddComponent<ApexHoloDecoy>();
		d.MoveDir = dir;
		go.Enabled = true;
	}

	private void SpawnArcSnare( Vector3 pos )
	{
		var go = new GameObject( Scene, true, "r5_arc_snare" );
		go.WorldPosition = pos;
		go.AddComponent<ApexArcSnare>().Attacker = _player.GameObject;
	}

	private void SpawnPortalPair( Vector3 start, Vector3 end )
	{
		if ( _wraithPortalStart.IsValid() ) _wraithPortalStart.Destroy();
		var a = new GameObject( Scene, true, "r5_wraith_portal_a" );
		var b = new GameObject( Scene, true, "r5_wraith_portal_b" );
		a.WorldPosition = start;
		b.WorldPosition = end;
		var pa = a.AddComponent<ApexVoidPortal>();
		var pb = b.AddComponent<ApexVoidPortal>();
		pa.LinkedPortal = pb;
		pb.LinkedPortal = pa;
		_wraithPortalStart = a;
	}

	private void SpawnElectricFenceNode( Vector3 pos )
	{
		var node = new GameObject( Scene, true, "r5_wattson_node" );
		node.WorldPosition = pos;
		var fence = node.AddComponent<ApexElectricFence>();
		fence.Attacker = _player.GameObject;
		if ( _lastFenceNode.IsValid() && _lastFenceNode.WorldPosition.Distance( pos ) < 520f )
			fence.LinkedNode = _lastFenceNode;
		_lastFenceNode = node;
	}

	private void SpawnInterceptionPylon( Vector3 pos )
	{
		var go = new GameObject( Scene, true, "r5_interception_pylon" );
		go.WorldPosition = pos;
		go.AddComponent<ApexInterceptionPylon>();
	}

	private void SpawnBarrage( Vector3 center, int count, float spread, float dmg, float delay, Color color )
	{
		var go = new GameObject( Scene, true, "r5_barrage" );
		go.WorldPosition = center;
		var b = go.AddComponent<ApexArtilleryBarrage>();
		b.Attacker = _player.GameObject;
		b.Count = count;
		b.Spread = spread;
		b.Damage = dmg;
		b.Delay = delay;
		b.BlastColor = color;
	}
}

[Title( "Apex Gravity Lift" ), Category( "Respawn" )]
public sealed class ApexGravityLift : Component
{
	[Property] public bool Persistent { get; set; }
	[Property] public float Duration { get; set; } = 10f;
	[Property] public float LiftHeight { get; set; } = 460f;
	[Property] public float LiftRadius { get; set; } = 74f;
	[Property] public float LiftSpeed { get; set; } = 470f;
	[Property] public float EjectUpSpeed { get; set; } = 260f;
	[Property] public float EjectHorSpeed { get; set; } = 380f;

	private sealed class LiftAudioState
	{
		public bool Active = true;
		public TimeSince LastSeen = 0;
		public List<SoundHandle> EnterHandles;
		public List<SoundHandle> RideHandles;
		public GameObject PlayerObj;
	}

	private TimeSince _age = 0;
	private PointLight _light;
	private GameObject _spiralObj;
	private GameObject _beamObj;
	private readonly Dictionary<Guid, LiftAudioState> _activeRiders = [];
	private readonly Dictionary<Guid, TimeSince> _exitSoundCd = [];
	private int _propLiftTick;

	private void StopRiderAudio( Guid id, LiftAudioState state, bool playExit )
	{
		state.Active = false;
		if ( state.EnterHandles is not null )
			foreach ( var h in state.EnterHandles )
				if ( h.IsValid() ) h.Stop( 0.15f );
		if ( state.RideHandles is not null )
			foreach ( var h in state.RideHandles )
				if ( h.IsValid() ) h.Stop( 0.15f );
		if ( playExit && state.PlayerObj.IsValid() && (!_exitSoundCd.TryGetValue( id, out var ecd ) || ecd > 0.8f) )
		{
			_exitSoundCd[id] = 0;
			ApexMilesPlayer.Play( "Nova_tac_Exit_1p", state.PlayerObj, world: false, volume: 0.65f );
		}
	}

	private void StopAllRiderAudio()
	{
		foreach ( var kv in _activeRiders )
			StopRiderAudio( kv.Key, kv.Value, playExit: false );
		_activeRiders.Clear();
	}

	protected override void OnDisabled() => StopAllRiderAudio();
	protected override void OnDestroy() => StopAllRiderAudio();

	protected override void OnStart()
	{
		var lightObj = new GameObject( GameObject, true, "grav_lift_light" );
		lightObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		lightObj.LocalPosition = Vector3.Up * 32f;
		_light = lightObj.AddComponent<PointLight>();
		_light.LightColor = new Color( 0.25f, 0.90f, 1f ) * 4.5f;
		_light.Radius = 240f;
		_light.Shadows = false;

		// Authentic swirling Apex gravity lift vortex visual column
		_spiralObj = new GameObject( GameObject, true, "grav_lift_spiral" );
		_spiralObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_spiralObj.LocalPosition = Vector3.Up * 6f;
		var stretchZ = MathF.Max( 4f, LiftHeight / 28.4f );
		_spiralObj.LocalScale = new Vector3( 22f, 22f, stretchZ );
		var sr = _spiralObj.AddComponent<SkinnedModelRenderer>();
		sr.UseAnimGraph = false;
		sr.RenderType = ModelRenderer.ShadowRenderType.Off;
		sr.Tint = new Color( 0.35f, 0.92f, 1.0f, 0.72f );
		var sm = _spiralObj.AddComponent<MountedModel>();
		sm.MountName = "r5";
		sm.ModelPath = "mdl/fx/fx_oly_grav_lift_spiral_stretch.rmdl";
		sm.Renderer = sr;

		_beamObj = new GameObject( GameObject, true, "grav_lift_beam" );
		_beamObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_beamObj.LocalPosition = Vector3.Up * 4f;
		_beamObj.LocalScale = new Vector3( 1.9f, 1.9f, MathF.Max( 0.2f, LiftHeight / 1152f ) );
		var br = _beamObj.AddComponent<SkinnedModelRenderer>();
		br.UseAnimGraph = false;
		br.RenderType = ModelRenderer.ShadowRenderType.Off;
		br.Tint = new Color( 0.28f, 0.88f, 1.0f, 0.55f );
		var bm = _beamObj.AddComponent<MountedModel>();
		bm.MountName = "r5";
		bm.ModelPath = "mdl/fx/nova_space_elevator_beam.rmdl";
		bm.Renderer = br;
	}

	protected override void OnUpdate()
	{
		if ( !Persistent && _age >= Duration ) { GameObject.Destroy(); return; }
		if ( _spiralObj.IsValid() )
			_spiralObj.LocalRotation = Rotation.FromYaw( Time.Now * 210f );
		if ( _beamObj.IsValid() )
			_beamObj.LocalRotation = Rotation.FromYaw( -Time.Now * 115f );
	}

	protected override void OnFixedUpdate()
	{
		var basePos = WorldPosition;
		var rSq = LiftRadius * LiftRadius;

		var insideNow = new HashSet<Guid>();

		// Reliably lift players whether walking in from ground or dropping from midair!
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || player.IsProxy || !player.Body.IsValid() ) continue;
			var d = player.WorldPosition - basePos;
			if ( d.WithZ( 0 ).LengthSquared > rSq ) continue;
			if ( d.z < -24f || d.z > LiftHeight + 28f ) continue;

			var pid = player.GameObject.Id;
			insideNow.Add( pid );
			if ( !_activeRiders.TryGetValue( pid, out var rideAudio ) )
			{
				rideAudio = new LiftAudioState { Active = true, LastSeen = 0, PlayerObj = player.GameObject };
				rideAudio.EnterHandles = ApexMilesPlayer.Play( "Nova_tac_Enter_1p", player.GameObject, world: false, volume: 0.65f, stillActive: () => rideAudio.Active );
				rideAudio.RideHandles = ApexMilesPlayer.Play( "Nova_tac_Ride_1p", player.GameObject, world: false, volume: 0.55f, loop: true, stillActive: () => rideAudio.Active );
				_activeRiders[pid] = rideAudio;
			}
			else
			{
				rideAudio.LastSeen = 0;
			}

			player.PreventGrounding( 0.16f );
			player.GroundObject = null;

			var vel = player.Body.Velocity;
			var horiz = vel.WithZ( 0 );
			// Gentle centering + crisp air-strafe control inside Horizon's gravity column
			var fwd = player.EyeTransform.Forward.WithZ( 0 ).Normal;
			var right = player.EyeTransform.Right.WithZ( 0 ).Normal;
			var wish = Vector3.Zero;
			if ( Input.Down( "forward" ) ) wish += fwd;
			if ( Input.Down( "backward" ) ) wish -= fwd;
			if ( Input.Down( "right" ) ) wish += right;
			if ( Input.Down( "left" ) ) wish -= right;
			if ( wish.LengthSquared > 0.01f )
				horiz = Vector3.Lerp( horiz, wish.Normal * 260f, Math.Clamp( Time.Delta * 5.5f, 0f, 1f ) );

			if ( d.z >= LiftHeight - 28f )
			{
				// Top of the lift: smooth hover + forward pop-out boost when pressing forward or jump!
				var ejectDir = wish.LengthSquared > 0.01f ? wish.Normal : fwd;
				if ( Input.Down( "jump" ) || wish.LengthSquared > 0.01f )
				{
					player.Body.Velocity = ejectDir * EjectHorSpeed + Vector3.Up * EjectUpSpeed;
					if ( _activeRiders.Remove( pid, out var ejected ) )
						StopRiderAudio( pid, ejected, playExit: true );
					insideNow.Remove( pid );
				}
				else
					player.Body.Velocity = new Vector3( horiz.x, horiz.y, MathX.Lerp( vel.z, 95f, Math.Clamp( Time.Delta * 8f, 0f, 1f ) ) );
			}
			else
			{
				var targetUp = MathX.Lerp( vel.z, LiftSpeed, Math.Clamp( Time.Delta * 10f, 0f, 1f ) );
				player.Body.Velocity = new Vector3( horiz.x, horiz.y, MathF.Max( targetUp, LiftSpeed * 0.76f ) );
			}
		}

		// Immediately stop looping ride audio once a player exits the gravity lift column.
		if ( _activeRiders.Count > 0 )
		{
			List<Guid> exited = null;
			foreach ( var kv in _activeRiders )
			{
				if ( !insideNow.Contains( kv.Key ) && kv.Value.LastSeen > 0.10f )
					(exited ??= []).Add( kv.Key );
			}
			if ( exited is not null )
			{
				foreach ( var id in exited )
				{
					if ( _activeRiders.Remove( id, out var st ) )
						StopRiderAudio( id, st, playExit: true );
				}
			}
		}

		// Also lift nearby physics props & Tridents (only when a player is nearby or on tactical lifts, throttled to ~12Hz so 37+ map lifts don't spam broadphase physics).
		if ( !Persistent || (++_propLiftTick & 3) == 0 )
		{
			var anyNear = !Persistent || insideNow.Count > 0;
			if ( !anyNear )
			{
				foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
				{
					if ( player.IsValid() && player.WorldPosition.DistanceSquared( basePos ) <= 2400f * 2400f )
					{
						anyNear = true;
						break;
					}
				}
			}
			if ( anyNear )
			{
				foreach ( var go in Scene.FindInPhysics( new Sphere( basePos + Vector3.Up * (LiftHeight * 0.5f), LiftHeight * 0.55f ) ) )
				{
					if ( go == GameObject || go.Components.GetInAncestorsOrSelf<PlayerController>() is not null ) continue;
					var d = go.WorldPosition - basePos;
					if ( d.WithZ( 0 ).LengthSquared > rSq || d.z < -20f || d.z > LiftHeight ) continue;
					if ( go.Components.GetInAncestorsOrSelf<Rigidbody>() is { MotionEnabled: true } rb )
						rb.Velocity = new Vector3( rb.Velocity.x, rb.Velocity.y, 410f );
				}
			}
		}
	}
}

[Hide]
public sealed class ApexBlackHole : Component
{
	public GameObject Attacker;
	private TimeSince _age = 0;
	private PointLight _light;

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.20f, 0.65f, 1f ) * 6f;
		_light.Radius = 280f;
		_light.Shadows = false;
	}

	protected override void OnUpdate()
	{
		if ( _age >= 6.0f )
		{
			ApexEffects.SpawnExplosion( Scene, WorldPosition, new Color( 0.30f, 0.78f, 1f ), 240f, 0.45f );
			GameObject.Destroy();
			return;
		}
		foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 360f ) ) )
		{
			if ( go == GameObject || go == Attacker ) continue;
			if ( go.Components.GetInAncestorsOrSelf<Rigidbody>() is { MotionEnabled: true } rb )
			{
				var pull = (WorldPosition - go.WorldPosition).Normal;
				rb.ApplyForce( pull * 28000f );
			}
		}
	}
}

[Hide]
public sealed class ApexDomeShield : Component
{
	private TimeSince _age = 0;
	private PointLight _light;

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 1f, 0.68f, 0.22f ) * 3.5f;
		_light.Radius = 260f;
		_light.Shadows = false;
	}

	protected override void OnUpdate()
	{
		if ( _age >= 12f ) { GameObject.Destroy(); return; }
	}
}

[Hide]
public sealed class ApexHoloDecoy : Component
{
	public Vector3 MoveDir = Vector3.Forward;
	private TimeSince _age = 0;

	protected override void OnUpdate()
	{
		if ( _age >= 14f ) { GameObject.Destroy(); return; }
		WorldPosition += MoveDir * (210f * Time.Delta);
	}
}

[Hide]
public sealed class ApexArcSnare : Component
{
	public GameObject Attacker;
	private TimeSince _age = 0;
	private TimeSince _tick = 0;

	protected override void OnUpdate()
	{
		if ( _age >= 5.0f ) { GameObject.Destroy(); return; }
		if ( _tick >= 0.45f )
		{
			_tick = 0;
			foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 160f ) ) )
			{
				if ( go == Attacker ) continue;
				if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmg )
					dmg.OnDamage( new DamageInfo( 10f, Attacker, GameObject ) { Position = WorldPosition } );
			}
		}
	}
}

[Hide]
public sealed class ApexVoidPortal : Component
{
	public ApexVoidPortal LinkedPortal;
	private TimeSince _age = 0;
	private TimeSince _tpCooldown = 2f;
	private PointLight _light;

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.45f, 0.62f, 1f ) * 5f;
		_light.Radius = 140f;
		_light.Shadows = false;
	}

	protected override void OnUpdate()
	{
		if ( _age >= 45f ) { GameObject.Destroy(); return; }
		if ( !LinkedPortal.IsValid() || _tpCooldown < 1.8f ) return;

		foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 48f ) ) )
		{
			if ( go.Components.GetInAncestorsOrSelf<PlayerController>() is { } player )
			{
				_tpCooldown = 0;
				LinkedPortal._tpCooldown = 0;
				player.WorldPosition = LinkedPortal.WorldPosition;
				ApexEffects.SpawnExplosion( Scene, LinkedPortal.WorldPosition, new Color( 0.45f, 0.62f, 1f ), 110f, 0.3f );
				ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", player.GameObject, world: false, volume: 0.7f );
				break;
			}
		}
	}
}

[Hide]
public sealed class ApexElectricFence : Component
{
	public GameObject Attacker;
	public GameObject LinkedNode;
	private TimeSince _age = 0;
	private TimeSince _tick = 0;
	private PointLight _light;

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.30f, 0.85f, 1f ) * 3.5f;
		_light.Radius = 120f;
		_light.Shadows = false;
	}

	protected override void OnUpdate()
	{
		if ( _age >= 45f ) { GameObject.Destroy(); return; }
		if ( _tick >= 0.4f && LinkedNode.IsValid() )
		{
			_tick = 0;
			var a = WorldPosition + Vector3.Up * 36f;
			var b = LinkedNode.WorldPosition + Vector3.Up * 36f;
			ApexEffects.SpawnTracer( Scene, a, b, ApexAmmoTheme.Energy );
			var tr = Scene.Trace.Ray( a, b ).WithoutTags( "trigger" ).Run();
			if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject != Attacker
				&& tr.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmg )
				dmg.OnDamage( new DamageInfo( 20f, Attacker, GameObject ) { Position = tr.EndPosition } );
		}
	}
}

[Hide]
public sealed class ApexInterceptionPylon : Component
{
	private TimeSince _age = 0;
	private TimeSince _tick = 0;
	private PointLight _light;

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.30f, 0.85f, 1f ) * 4f;
		_light.Radius = 240f;
		_light.Shadows = false;
	}

	protected override void OnUpdate()
	{
		if ( _age >= 35f ) { GameObject.Destroy(); return; }
		if ( _tick >= 0.5f )
		{
			_tick = 0;
			foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 340f ) ) )
			{
				if ( go.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } player )
					ApexEffects.SpawnTracer( Scene, WorldPosition + Vector3.Up * 32f, player.WorldPosition + Vector3.Up * 44f, ApexAmmoTheme.Energy );
			}
		}
	}
}

[Hide]
public sealed class ApexArtilleryBarrage : Component
{
	public GameObject Attacker;
	public int Count = 10;
	public float Spread = 300f;
	public float Damage = 45f;
	public float Delay = 1.5f;
	public Color BlastColor = new( 1f, 0.42f, 0.12f );

	private TimeSince _age = 0;
	private int _fired;

	protected override void OnUpdate()
	{
		if ( _age < Delay ) return;
		var elapsed = (float)_age - Delay;
		var targetCount = Math.Min( Count, (int)(elapsed / 0.14f) + 1 );
		while ( _fired < targetCount )
		{
			_fired++;
			var offset = new Vector3( Random.Shared.Float( -Spread, Spread ), Random.Shared.Float( -Spread, Spread ), 0f );
			var pos = WorldPosition + offset;
			ApexEffects.SpawnExplosion( Scene, pos, BlastColor, 200f, 0.4f );
			ApexMilesPlayer.PlayAt( "JumpPad_Explo", pos, 0.85f );
			foreach ( var go in Scene.FindInPhysics( new Sphere( pos, 210f ) ) )
			{
				if ( go == Attacker ) continue;
				if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmg )
					dmg.OnDamage( new DamageInfo( Damage, Attacker, GameObject ) { Position = pos } );
			}
		}
		if ( _fired >= Count )
			GameObject.Destroy();
	}
}
