namespace Marathon;

/// <summary>
/// The sounds each gun makes, from the sound records its gun record links to: sound tags, 0 where it has none.
/// Shot is the whole layered gunshot; First and Last are the short accents on the first round of a
/// burst and when firing stops; Remote is the shot as others hear it; Cues is the table that gives
/// the clips' cues their sounds.
/// </summary>
internal sealed record GunSounds( uint Cues, uint Shot, uint Remote, uint Dry, uint First = 0, uint Last = 0, uint Charge = 0, uint Hold = 0 )
{
	static readonly Dictionary<string, GunSounds> _all = new()
	{
		["Longshot"] = new( 0x80AA1157, 0x80B812A2, 0x80B8126D, 0x80A6AB72, Last: 0x80B8126A ),
		["Hardline PR"] = new( 0x80AA1BC7, 0x80B8124F, 0x80B81261, 0x80A6AC17, Last: 0x80B8125A ),
		["Impact HAR"] = new( 0x80AA1834, 0x80B8122C, 0x80B810A5, 0x80A6AC17, First: 0x80B81219, Last: 0x80B81248 ),
		["Bully SMG"] = new( 0x80AA3D52, 0x80B812E3, 0x80B812E8, 0x80A6AE60, First: 0x80B812EB, Last: 0x80B812E1 ),
		["BR33 Volley Rifle"] = new( 0x80AA5A5A, 0x80A6BA98, 0x80A6BB55, 0x80A6AC17, First: 0x80A6BB1D, Last: 0x80A6BAEB ),
		["Misriah 2442"] = new( 0x80AA188A, 0x80B81227, 0x80B811EC, 0x80B80FC6, Last: 0x80B81170 ),
		["WSTR Combat Shotgun"] = new( 0x80AA3029, 0x80B8123C, 0x80B8124B, 0x80B80FC6, Last: 0x80B81237 ),
		["V75 Scar"] = new( 0x80AA1B97, 0x80B81126, 0x80A6B599, 0x80A6AE60, First: 0x80B81123, Last: 0x80B81113 ),
		["V22 Volt Thrower"] = new( 0x80AA2FC3, 0x80B8128B, 0x80A6B3B0, 0x80A6AE60, First: 0x80B81280, Last: 0x80B81297 ),
		["V66 Lookout"] = new( 0x80AA3F91, 0x80A6B86D, 0x80A6B898, 0x80A6AC17, Last: 0x80A6B88D, Charge: 0x80A6B763, Hold: 0x80A6B7AC ),
		["V85 Circuit Breaker"] = new( 0x80AA3E45, 0x80A6B798, 0x80B8125C, 0x80B80FC6, Last: 0x80A6B71A, Charge: 0x80A6B6D2, Hold: 0x80A6B7B3 ),
		["Overrun AR"] = new( 0x80AA1BED, 0x80B81243, 0, 0x80A6AC17, First: 0x80B81241, Last: 0x80B8123A ),
		["M77 Assault Rifle"] = new( 0x80AA209D, 0x80B81213, 0x80B80F46, 0x80A6AC17, First: 0x80B81146, Last: 0x80B8122A ),
		["Twin Tap HBR"] = new( 0x80AA3F07, 0x80A6B863, 0x80A6B80F, 0x80A6AC17, First: 0x80A6B873, Last: 0x80A6B83C ),
		["Copperhead RF"] = new( 0x80AA4CAD, 0x80A6B995, 0x80A6B7DE, 0x80A6AE60, First: 0x80A6B99D, Last: 0x80A6B97A ),
		["V00 Zeus RG"] = new( 0x80AA1C19, 0x80B80FE6, 0x80B8105B, 0x80A6AB72, Charge: 0x80B81073, Hold: 0x80B80F4E ),
		["Ares RG"] = new( 0x80AA454B, 0x80A6BAD9, 0x80A6BAA0, 0x80A6AB72, Charge: 0x80A6B9FE ),
		["V99 Channel Rifle"] = new( 0x80AA1ED2, 0x80B812F6, 0x80B812FE, 0x80A6AB72, Last: 0x80B812F9, Charge: 0x80B81073, Hold: 0x80B80F4E ),
		["BRRT SMG"] = new( 0x80AA1EF5, 0x80B812A7, 0x80B81285, 0x80A6AE60, First: 0x80B81291, Last: 0x80B812B7 ),
		["KKV-9SD"] = new( 0x80AA3BB6, 0x80A6B90E, 0x80A6B428, 0x80A6AE60, First: 0x80A6B93A, Last: 0x80A6B8F4 ),
		["Retaliator LMG"] = new( 0x80AA2052, 0x80A6B33A, 0x80A6B20D, 0x80A6AC17, First: 0x80A6B2D4, Last: 0x80A6B28F ),
		["Conquest LMG"] = new( 0x80AA3ECD, 0x80B812A4, 0x80A6B52A, 0x80A6AC17, First: 0x80B8129D, Last: 0x80B812BA ),
		["Demolition HMG"] = new( 0x80AA461E, 0x80B8111E, 0x80B810FE, 0x80A6AC17, First: 0x80B8110E, Last: 0x80B8115A ),
		["Outland"] = new( 0x80AA3D85, 0x80A6B57C, 0x80A6B5B3, 0x80A6AB72, Last: 0x80A6B511 ),
		["Repeater HPR"] = new( 0x80AA3E10, 0x80A6B7EF, 0x80B8124D, 0x80A6AC17, Last: 0x80A6B7FA ),
		["Stryder M1T"] = new( 0x80AA4022, 0x80A6B7D4, 0x80A6B7E3, 0x80A6AC17, Last: 0x80A6B79E ),
		["Biotoxic Disinjector"] = new( 0x80AA4B25, 0x80A6B828, 0x80A6B818, 0x80A6AC17, First: 0x80A6B831, Last: 0x80A6B884 ),
		["Magnum MC"] = new( 0x80AA2B4F, 0x80B8113A, 0x80B810EB, 0x80A6AE60, Last: 0x80B810AE ),
		["V11 Punch"] = new( 0x80AA2B9D, 0x80B812D6, 0x80B812CE, 0x80A6AE60 ),
		["CE Tactical Sidearm"] = new( 0x80AA3DF2, 0x80A6B71F, 0x80A6B7AE, 0x80A6AE60, Last: 0x80A6B6DB ),
		["D54 Battle Pistol"] = new( 0x80AA4A8D, 0x80A6B960, 0x80A6B87C, 0x80A6AE60, First: 0x80A6B94E, Last: 0x80A6B98A ),
	};

	/// <summary>A variant (V99 Watchtower, V85 Free-Tail) sounds like the gun it is built on.</summary>
	public static GunSounds For( string name )
	{
		if ( name is null ) return null;
		if ( _all.TryGetValue( name, out var sounds ) ) return sounds;
		var family = name.Split( ' ' )[0];
		return _all.FirstOrDefault( x => x.Key.StartsWith( family + " " ) ).Value;
	}
}
