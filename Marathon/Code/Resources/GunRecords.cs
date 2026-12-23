namespace Marathon;

/// <summary>Where an attachment mounts: the FNV-1 hash of its marker's name in the gun's marker list.</summary>
internal static class Socket
{
	public const uint Scope = 0xA500D3AF;      // attachment_scope
	public const uint Muzzle = 0x6F1709EA;     // attachment_muzzle
	public const uint Barrel = 0x0078E865;     // attachment_barrel
	public const uint Magazine = 0xD6204E92;   // attachment_mag
	public const uint Foregrip = 0x88116137;   // attachment_foregrip
	public const uint Generator = 0xB8FF00A4;  // attachment_generator
	public const uint PrimaryFire = 0xF2A071CC;     // primary_fire
	public const uint Ejection = 0x3DD85F0D;        // vfx_ejection
}

/// <summary>
/// One gun as the game puts it together, read from its gun record in the sandbox packages: the
/// skeleton its parts move on, the list of mounting points, the attachments it comes with, and
/// the clips that move the gun and the arms. Tags are 0 where the gun has no such clip.
/// </summary>
/// <param name="Gun">
/// Clips on the gun's own skeleton: idle, fire, reload from empty, reload with rounds left. The game has two
/// sets, one for the view model and one for the runner's body; these are the view model's, which move the
/// magazine along with the hands of <paramref name="Arms"/>.
/// </param>
/// <param name="Arms">First-person clips: hip fire, aimed fire, the two reloads.</param>
internal sealed record GunRecord( uint Skeleton, uint Markers, GunRecord.GunClips Gun, GunRecord.ArmClips Arms )
{
	/// <summary>Enter, Loop and Exit are set when the gun loads one round at a time.</summary>
	internal sealed record GunClips( uint Idle, uint Fire, uint ReloadEmpty, uint ReloadPartial, uint Enter = 0, uint Loop = 0, uint Exit = 0, uint EnterEmpty = 0 );
	internal sealed record ArmClips( uint Fire, uint AdsFire, uint ReloadEmpty, uint ReloadPartial, uint Enter = 0, uint Loop = 0, uint Exit = 0, uint EnterEmpty = 0 );

	/// <summary>The attachments of the gun's default loadout.</summary>
	public (uint Socket, uint Model)[] Attachments { get; init; } = [];

	public bool Pistol { get; init; }

	/// <summary>Published handling figures (tauceti.gg): seconds to aim and to equip, recoil percentage, zoom.</summary>
	public float AdsTime { get; init; } = 0.4f;
	public float EquipTime { get; init; } = 0.9f;
	public float Recoil { get; init; } = 80f;
	public float Zoom { get; init; } = 1.2f;

	/// <summary>A gun that is another gun with different numbers uses that gun's record.</summary>
	static readonly Dictionary<string, (string Base, float Zoom)> Variants = new()
	{
		["M77 Omnipositor"] = ("M77 Assault Rifle", 1.2f),
		["DRRVISH"] = ("BRRT SMG", 1.4f),
		["Salt Wages"] = ("Retaliator LMG", 2.5f),
		["V85 Free-Tail"] = ("V85 Circuit Breaker", 1.1f),
		["V99 Watchtower"] = ("V99 Channel Rifle", 4.01f),
	};

	public static GunRecord For( string name )
	{
		if ( name is null ) return null;
		if ( Variants.TryGetValue( name, out var v ) ) return All[v.Base] with { Zoom = v.Zoom };
		return All.GetValueOrDefault( name );
	}

	/// <summary>Every attachment some gun comes with.</summary>
	public static IEnumerable<uint> Parts => All.Values.SelectMany( x => x.Attachments ).Select( x => x.Model );

	static readonly Dictionary<string, GunRecord> All = new()
	{
		["Longshot"] = new( 0x80A6D5C7, 0x80AA117C, new( 0x80A769FD, 0x80A769FE, 0x80A769F9, 0x80A76A26 ), new( 0x80A76A60, 0x80A76ADA, 0x80A76B2A, 0x80A76BC0 ) )
		{
			Attachments = [(Socket.Barrel, 0x80AB6359), (Socket.Scope, 0x80AB66C5), (Socket.Magazine, 0x80AB631B)],
			AdsTime = 0.66f,
			EquipTime = 0.9f,
			Recoil = 60f,
			Zoom = 4f,
		},
		["Hardline PR"] = new( 0x80AA1BC3, 0x80AA1BD8, new( 0x80A7676C, 0x80A76775, 0x80A7676D, 0x80A76766 ), new( 0x80A76C0E, 0x80A76BA4, 0x80A76B6D, 0x80A76AD0 ) )
		{
			Attachments = [(Socket.Barrel, 0x80AB65A1), (Socket.Magazine, 0x80AB649B), (Socket.Scope, 0x80AB64F8)],
			AdsTime = 0.45f,
			EquipTime = 0.94f,
			Recoil = 103.2f,
			Zoom = 1.2f,
		},
		["Impact HAR"] = new( 0x80AA1830, 0x80AA1845, new( 0x80A7673D, 0x80A76748, 0x80A7674B, 0x80A7673B ), new( 0x80A76A78, 0x80A76A3A, 0x80A76A49, 0x80A76ACF ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6732), (Socket.Magazine, 0x80AB6828)],
			AdsTime = 0.8f,
			EquipTime = 0.9f,
			Recoil = 100f,
			Zoom = 1.2f,
		},
		["Bully SMG"] = new( 0x80AA1830, 0x80AA3D59, new( 0x80A7673D, 0x80A76748, 0x80A7674B, 0x80A7673B ), new( 0x80A76A78, 0x80A76A3A, 0x80A76A49, 0x80A76ACF ) )
		{
			Attachments = [(Socket.Scope, 0x80AB65D2), (Socket.Magazine, 0x80AB6544)],
			AdsTime = 0.35f,
			EquipTime = 0.9f,
			Recoil = 82f,
			Zoom = 1.1f,
		},
		["BR33 Volley Rifle"] = new( 0x80AA1830, 0x80AA5A66, new( 0x80A7673D, 0x80A76748, 0x80A7674B, 0x80A7673B ), new( 0x80A76A78, 0x80A76A3A, 0x80A76A49, 0x80A76ACF ) )
		{
			Attachments = [(Socket.Magazine, 0x80A71D12), (Socket.Scope, 0x80A71E7C), (Socket.Barrel, 0x80A71D7A)],
			AdsTime = 0.4f,
			EquipTime = 0.94f,
			Recoil = 87.3f,
			Zoom = 1.4f,
		},
		["Misriah 2442"] = new( 0x80AA1884, 0x80AA189B, new( 0x80A76731, 0x80A76712, 0x80A7671B, 0x80A76720, 0x80A76714, 0x80A76720, 0x80A7670E, 0x80A76726 ), new( 0x80A76AAD, 0x80A76A19, 0x80A76A93, 0x80A76BB2, 0x80A76A05, 0x80A76BB2, 0x80A76B7B, 0x80A76A01 ) )
		{
			Attachments = [(Socket.Foregrip, 0x80AB65F2)],
			AdsTime = 0.42f,
			EquipTime = 0.9f,
			Recoil = 93f,
			Zoom = 1.1f,
		},
		["WSTR Combat Shotgun"] = new( 0x80A6DDEE, 0x80AA3038, new( 0x80A76C44, 0x80A76C43, 0x80A76C45, 0x80A76C47 ), new( 0x80A76A22, 0x80A76C3E, 0x80A76B32, 0x80A76A0F ) )
		{
			Attachments = [],
			AdsTime = 0.42f,
			EquipTime = 0.9f,
			Recoil = 50.5f,
			Zoom = 1.1f,
		},
		["V75 Scar"] = new( 0x80AA1B93, 0x80AA1BB6, new( 0x80A76618, 0, 0x80A7671F, 0x80A7671F ), new( 0x80A76BD2, 0x80A76A46, 0x80A76A45, 0x80A76A45 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6580), (Socket.Magazine, 0x80AB6468)],
			AdsTime = 0.36f,
			EquipTime = 0.9f,
			Recoil = 91f,
			Zoom = 1.2f,
		},
		["V22 Volt Thrower"] = new( 0x80AA2FBF, 0x80AA2FD2, new( 0x80A76729, 0, 0x80A76718, 0x80A76718 ), new( 0x80A76AE7, 0x80A76A20, 0x80A76BB9, 0x80A76A66 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6968), (Socket.Magazine, 0x80AB6468)],
			AdsTime = 0.4f,
			EquipTime = 0.9f,
			Recoil = 98f,
			Zoom = 1.4f,
		},
		["V66 Lookout"] = new( 0x80AA3F8D, 0x80AA3FA1, new( 0x80A768FF, 0, 0x80A76901, 0x80A76901 ), new( 0x80A76A43, 0x80A76A16, 0x80A76A7F, 0x80A76A7F ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6580), (Socket.Magazine, 0x80AB6468), (Socket.Muzzle, 0x80A71EB2)],
			AdsTime = 0.35f,
			EquipTime = 0.94f,
			Recoil = 49.6f,
			Zoom = 1.4f,
		},
		["V85 Circuit Breaker"] = new( 0x80AA3E41, 0x80AA3E54, new( 0x80A7680B, 0, 0x80A76808, 0x80A76808 ), new( 0x80A76BDF, 0x80A76ACB, 0x80A76C00, 0x80A76C00 ) )
		{
			Attachments = [(Socket.Foregrip, 0x80A71EF3), (Socket.Magazine, 0x80AB6431)],
			AdsTime = 0.42f,
			EquipTime = 0.76f,
			Recoil = 86.5f,
			Zoom = 1.1f,
		},
		["Overrun AR"] = new( 0x80AA1BC3, 0x80AA1BFA, new( 0x80A7673C, 0x80A7673A, 0x80A7676F, 0x80A76778 ), new( 0x80A76A4C, 0x80A76C31, 0x80A76B53, 0x80A76BC8 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6799), (Socket.Magazine, 0x80AB699C)],
			AdsTime = 0.43f,
			EquipTime = 0.94f,
			Recoil = 65.7f,
			Zoom = 1.2f,
		},
		["M77 Assault Rifle"] = new( 0x80AA1BC3, 0x80AA20A5, new( 0x80A7673C, 0x80A7673A, 0x80A7676F, 0x80A76778 ), new( 0x80A76A4C, 0x80A76C31, 0x80A76B53, 0x80A76BC8 ) )
		{
			Attachments = [(Socket.Barrel, 0x80AB63FD), (Socket.Magazine, 0x80AB699C), (Socket.Scope, 0x80AB6B2F)],
			AdsTime = 0.5f,
			EquipTime = 0.94f,
			Recoil = 114f,
			Zoom = 1.2f,
		},
		["Twin Tap HBR"] = new( 0x80AA1BC3, 0x80AA3F0F, new( 0x80A7676C, 0x80A76775, 0x80A7676D, 0x80A76766 ), new( 0x80A76B61, 0x80A76BF4, 0x80A76B6D, 0x80A76AD0 ) )
		{
			Attachments = [(Socket.Barrel, 0x80A71E63), (Socket.Magazine, 0x80A71D31), (Socket.Scope, 0x80A71740)],
			AdsTime = 0.35f,
			EquipTime = 0.94f,
			Recoil = 100f,
			Zoom = 1.4f,
		},
		["Copperhead RF"] = new( 0x80AA1BC3, 0x80AA4CB4, new( 0x80A7673C, 0x80A7673A, 0x80A7676F, 0x80A76778 ), new( 0x80A76A4C, 0x80A76C31, 0x80A76B53, 0x80A76BC8 ) )
		{
			Attachments = [(Socket.Muzzle, 0x80A71DA7), (Socket.Scope, 0x80A7190E), (Socket.Magazine, 0x80A71E33)],
			AdsTime = 0.43f,
			EquipTime = 0.9f,
			Recoil = 90f,
			Zoom = 1.1f,
		},
		["V00 Zeus RG"] = new( 0x80AA1C0A, 0x80AA1C29, new( 0x80A76743, 0x80A7675A, 0x80A7674E, 0x80A7674E ), new( 0x80A76B41, 0x80A76BE2, 0x80A76B42, 0x80A76B42 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6B9F), (Socket.Magazine, 0x80AB6431), (Socket.Generator, 0x80AB63D3)],
			AdsTime = 0.55f,
			EquipTime = 0.94f,
			Recoil = 100f,
			Zoom = 2f,
		},
		["Ares RG"] = new( 0x80AA4547, 0x80AA4559, new( 0x80A767FD, 0x80A76812, 0x80A76804, 0x80A76801 ), new( 0x80A76B87, 0, 0x80A76B99, 0x80A76A99 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6237), (Socket.Magazine, 0x80A71CE1), (Socket.Generator, 0x80A71D52)],
			AdsTime = 0.5f,
			EquipTime = 0.94f,
			Recoil = 33.8f,
			Zoom = 2.5f,
		},
		["V99 Channel Rifle"] = new( 0x80AA1ECE, 0x80AA1EE0, new( 0x80A76791, 0, 0x80A7678B, 0x80A7678B ), new( 0x80A76A3F, 0, 0x80A76A2A, 0x80A76A2A ) )
		{
			Attachments = [(Socket.Scope, 0x80AB688F), (Socket.Magazine, 0x80AB6431), (Socket.Muzzle, 0x80AB69DD)],
			AdsTime = 0.76f,
			EquipTime = 1.2f,
			Recoil = 95f,
			Zoom = 4f,
		},
		["BRRT SMG"] = new( 0x80AA1EF1, 0x80AA1F07, new( 0x80A7677D, 0x80A76793, 0x80A7679C, 0x80A76787 ), new( 0x80A76AAE, 0x80A76A0E, 0x80A76A3D, 0x80A76B73 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6806)],
			AdsTime = 0.35f,
			EquipTime = 0.9f,
			Recoil = 143.6f,
			Zoom = 1.1f,
		},
		["KKV-9SD"] = new( 0x80AA3BB2, 0x80AA3BC4, new( 0x80A76888, 0x80A767E7, 0x80A767F7, 0x80A767ED ), new( 0x80A76BA1, 0x80A76AB9, 0x80A76AD4, 0x80A76B22 ) )
		{
			Attachments = [],
			AdsTime = 0.4f,
			EquipTime = 0.9f,
			Recoil = 95f,
			Zoom = 1.1f,
		},
		["Retaliator LMG"] = new( 0x80AA2048, 0x80AA206A, new( 0x80A7677C, 0x80A76789, 0x80A7679D, 0x80A7679B ), new( 0x80A76A90, 0x80A76A4B, 0x80A76B08, 0x80A76B28 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB651F), (Socket.Magazine, 0x80AB6715)],
			AdsTime = 0.62f,
			EquipTime = 1.41f,
			Recoil = 80f,
			Zoom = 1.2f,
		},
		["Conquest LMG"] = new( 0x80AA2048, 0x80AA3ED4, new( 0x80A7677C, 0x80A76789, 0x80A7679D, 0x80A7679B ), new( 0x80A76A90, 0x80A76A4B, 0x80A76B08, 0x80A76B28 ) )
		{
			Attachments = [(Socket.Scope, 0x80A71E13), (Socket.Magazine, 0x80A70DC1)],
			AdsTime = 0.8f,
			EquipTime = 1.2f,
			Recoil = 90f,
			Zoom = 1.2f,
		},
		["Demolition HMG"] = new( 0x80AA2048, 0x80AA4625, new( 0x80A7677C, 0x80A76797, 0x80A7679D, 0x80A7679B ), new( 0x80A76B4A, 0x80A76C05, 0x80A76B08, 0x80A76B28 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB64D7), (Socket.Magazine, 0x80AB6611)],
			AdsTime = 0.76f,
			EquipTime = 1.2f,
			Recoil = 57.5f,
			Zoom = 1.2f,
		},
		["Outland"] = new( 0x80AA3D81, 0x80AA3D94, new( 0x80A76874, 0x80A76817, 0x80A7681A, 0x80A768A5 ), new( 0x80A76A65, 0x80A76A94, 0x80A76B4B, 0x80A76BA0 ) )
		{
			Attachments = [(Socket.Scope, 0x80A71FF5), (Socket.Barrel, 0x80A71F84)],
			AdsTime = 0.44f,
			EquipTime = 1.7f,
			Recoil = 95f,
			Zoom = 4f,
		},
		["Repeater HPR"] = new( 0x80AA3E0C, 0x80AA3E1F, new( 0x80A76810, 0x80A76807, 0x80A76837, 0x80A76837, 0x80A7689A, 0x80A76837, 0x80A7680E, 0x80A7689A ), new( 0x80A76AB0, 0x80A76ACA, 0x80A76A29, 0x80A76A29, 0x80A76BC2, 0x80A76A29, 0x80A76AF7, 0x80A76BC2 ) )
		{
			Attachments = [(Socket.Barrel, 0x80A71DD6), (Socket.Scope, 0x80A71ED1)],
			AdsTime = 0.34f,
			EquipTime = 0.9f,
			Recoil = 57.8f,
			Zoom = 1.2f,
		},
		["Stryder M1T"] = new( 0x80AA401E, 0x80AA4031, new( 0x80A7690F, 0x80A7690E, 0x80A76911, 0x80A76919 ), new( 0x80A76A7A, 0x80A76A5D, 0x80A76A74, 0x80A76A2B ) )
		{
			Attachments = [(Socket.Barrel, 0x80AB60A5), (Socket.Magazine, 0x80A71F35), (Socket.Scope, 0x80AB6106)],
			AdsTime = 0.35f,
			EquipTime = 0.94f,
			Recoil = 90f,
			Zoom = 1.4f,
		},
		["Biotoxic Disinjector"] = new( 0x80AA4B21, 0x80AA4B38, new( 0x80A767F1, 0x80A767DA, 0x80A767E4, 0x80A767E4 ), new( 0x80A76A64, 0, 0x80A76B13, 0x80A76B13 ) )
		{
			Attachments = [],
			AdsTime = 0.4f,
			EquipTime = 0.85f,
			Recoil = 85f,
			Zoom = 1.2f,
		},
		["Magnum MC"] = new( 0x80AA2B4A, 0x80AA2B5F, new( 0x80A767BD, 0x80A767E8, 0x80A767B5, 0x80A767AD ), new( 0x80A76868, 0x80A768D7, 0x80A768E0, 0x80A76867 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB67D7)],
			Pistol = true,
			AdsTime = 0.38f,
			EquipTime = 0.8f,
			Recoil = 130.6f,
			Zoom = 1.4f,
		},
		["V11 Punch"] = new( 0x80AA2B90, 0x80AA2BAD, new( 0x80A767CB, 0, 0x80A767CA, 0x80A767CA ), new( 0x80A768AF, 0x80A768BB, 0x80A76883, 0x80A76883 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB6775), (Socket.Magazine, 0x80AB6468)],
			Pistol = true,
			AdsTime = 0.3f,
			EquipTime = 0.8f,
			Recoil = 76.5f,
			Zoom = 1.1f,
		},
		["CE Tactical Sidearm"] = new( 0x80AA3DEE, 0x80AA3E00, new( 0x80A76803, 0x80A767FA, 0x80A76806, 0x80A767FB ), new( 0x80A7686E, 0x80A768EB, 0x80A768BC, 0x80A768BF ) )
		{
			Attachments = [(Socket.Scope, 0x80A71CA3), (Socket.Magazine, 0x80A71FA3)],
			Pistol = true,
			AdsTime = 0.33f,
			EquipTime = 0.8f,
			Recoil = 43f,
			Zoom = 1.1f,
		},
		["D54 Battle Pistol"] = new( 0x80AA4A8B, 0x80AA4A9C, new( 0x80A767D7, 0x80A767E0, 0x80A767E2, 0x80A767D4 ), new( 0x80A768B8, 0x80A768DC, 0x80A76887, 0x80A768A6 ) )
		{
			Attachments = [(Socket.Scope, 0x80AB607E), (Socket.Magazine, 0x80A71F62)],
			Pistol = true,
			AdsTime = 0.33f,
			EquipTime = 0.9f,
			Recoil = 93.5f,
			Zoom = 1.3f,
		},
	};
}
