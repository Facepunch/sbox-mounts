namespace IdTech3.jedi;

/// <summary>Asset mappings from codemp/cgame/cg_weaponinit.c and fx_*.c.</summary>
public static class JediWeaponPresentation
{
	public static string Group( JediWeaponId id ) => id switch
	{
		JediWeaponId.BlasterPistol or JediWeaponId.Bryar => "bryar",
		JediWeaponId.Blaster => "blaster",
		JediWeaponId.Bowcaster => "bowcaster",
		JediWeaponId.Repeater => "repeater",
		JediWeaponId.Demp2 => "demp2",
		JediWeaponId.Flechette => "flechette",
		JediWeaponId.RocketLauncher => "rocket",
		JediWeaponId.Concussion => "concussion",
		JediWeaponId.Disruptor => "disruptor",
		JediWeaponId.Thermal => "thermal",
		JediWeaponId.TripMine => "tripMine",
		_ => null
	};
	public static string Muzzle( JediWeaponId id, bool secondary )
	{
		var group = Group( id );
		if ( group == null )
			return null;
		bool alternate = secondary && id is JediWeaponId.Blaster or JediWeaponId.RocketLauncher or JediWeaponId.Concussion;
		return group + (alternate ? "/altmuzzle_flash" : "/muzzle_flash");
	}
	public static string Projectile( JediWeaponId id, bool secondary ) => id switch
	{
		JediWeaponId.BlasterPistol => "bryar/shot",
		JediWeaponId.Bryar => secondary ? "bryar/crackleShot" : "bryar/shot",
		JediWeaponId.Blaster => "blaster/shot",
		JediWeaponId.Bowcaster => "bowcaster/shot",
		JediWeaponId.Repeater => secondary ? "repeater/alt_projectile" : "repeater/projectile",
		JediWeaponId.Demp2 => "demp2/projectile",
		JediWeaponId.Flechette => secondary ? "flechette/alt_shot" : "flechette/shot",
		JediWeaponId.RocketLauncher => "rocket/shot",
		JediWeaponId.Concussion => "concussion/shot",
		_ => null
	};
	public static string Impact( JediWeaponId id, bool secondary, bool flesh = false ) => id switch
	{
		JediWeaponId.Thermal => "thermal/explosion",
		JediWeaponId.TripMine or JediWeaponId.DetPack => "tripMine/explosion",
		JediWeaponId.RocketLauncher => "rocket/explosion",
		JediWeaponId.Concussion => secondary ? "concussion/alt_hit" : "concussion/explosion",
		JediWeaponId.Repeater when secondary => "repeater/concussion",
		JediWeaponId.Flechette when secondary => "flechette/alt_blow",
		JediWeaponId.Bowcaster => "bowcaster/explosion",
		JediWeaponId.Bryar when secondary => "bryar/wall_impact3",
		JediWeaponId.Disruptor when secondary => "disruptor/alt_hit",
		_ => Group( id ) is { } group ? group + (flesh ? "/flesh_impact" : "/wall_impact") : null
	};

	public static void Beam( Scene scene, JediWeaponId id, Vector3 start, Vector3 end, bool secondary )
	{
		string shader = id == JediWeaponId.Disruptor ? "gfx/effects/redLine" : "gfx/misc/blueLine";
		JediWeaponEffects.Line( scene, start, end, Color.White, secondary ? 10 : 6, secondary ? .175f : .15f, shader );
		if ( id == JediWeaponId.Disruptor && secondary )
			JediWeaponEffects.Line( scene, start, end, new Color( .8f, .7f, 0 ), 7, .15f, "gfx/misc/whiteLine2" );
	}
}
