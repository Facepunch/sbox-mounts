namespace Doom.LegacyOfRust;

internal static class Projectiles
{
	internal static readonly ThingType GhoulBall = new( -19, "ghoul_fireball", ThingCategory.Projectile, "GBAL", "AB", 4, 6, 8,
		ThingTypeFlags.Bright, Death: new( "APBX", "CBCDE", 5, ["GBAL"] ) );
	internal static readonly ThingType VassagoFlame = new( -20, "vassago_flame", ThingCategory.Projectile, "VFLM", "AB", 4, 6, 16,
		ThingTypeFlags.Bright, Death: new( "VFLM", "CDEFGHFGHFGHFGHFGHFGHFGHIJKLMNOPQ", 4 ) );
	internal static readonly ThingType IncineratorFlame = new( -21, "incinerator_flame", ThingCategory.Projectile, "IFLM", "ABCDEFGH", 2, 13, 8,
		ThingTypeFlags.Bright, Death: new( "IFLM", "IJIJKJKLKLMLMNMNONOPOP", 2 ) );
	internal static readonly ThingType Heatwave = new( -22, "heatwave", ThingCategory.Projectile, "HETB", "ABC", 3, 16, 8,
		ThingTypeFlags.Bright, Death: new( "HETB", "DEFGHI", 3 ) );

	internal static readonly ThingType[] All = [GhoulBall, VassagoFlame, IncineratorFlame, Heatwave];

	internal static (int Speed, int Step, string Launch, string Impact)? Flight( string sprite ) => sprite switch
	{
		"HETB" => (20, 10, null, "DSHETXPL"),
		"IFLM" => (40, 5, "DSINCBRN", null),
		"VFLM" => (15, 5, "DSINCBRN", "DSFIRXPL"),
		"GBAL" => (15, 3, "DSFIRSHT", "DSFIRXPL"),
		_ => null
	};
}
