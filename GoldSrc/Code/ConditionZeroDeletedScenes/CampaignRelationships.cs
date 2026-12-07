using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.ConditionZeroDeletedScenes;

internal enum CampaignClass
{
	Player, Bystander, Ts1, Ts2, Cts1, Cts2, TerroristHostage, CounterTerroristHostage,
	TerroristVip, CounterTerroristVip, Civilian
}

internal static class CampaignRelationships
{
	// Campaign groups from the game's disposition table, in CampaignClass order.
	// The stock engine ranks dislike (1) below hate (2) when both targets are visible.
	static readonly sbyte[,] Dispositions =
	{
		// Player, NPC, TS1, TS2, CTS1, CTS2, TH, CTH, TVIP, CTVIP, CIV
		{       0,   0,   0,   0,    0,    0,  0,   0,    0,     0,   0 },
		{      -2,  -2,   0,   0,    0,    0,  0,   0,    0,     0,   0 },
		{       2,   0,  -2,   2,    2,    2,  0,  -2,   -2,     2,   0 },
		{       2,   0,   2,  -2,    2,    2,  0,  -2,   -2,     2,   0 },
		{      -2,   0,   2,   2,   -2,    1, -2,   0,    2,    -2,   0 },
		{      -2,   0,   2,   2,    1,   -2, -2,   0,    2,    -2,   0 },
		{      -2,   0,   0,   0,   -2,   -2, -2,   0,    0,    -2,   0 },
		{       0,   0,  -2,  -2,    0,    0,  0,  -2,   -2,     0,   0 },
		{       1,   0,  -2,   1,    2,    2,  0,  -2,   -2,     2,   0 },
		{      -2,   0,   2,   2,   -2,    1, -2,   0,    2,    -2,   0 },
		{       0,   0,   0,   0,    0,    0,  0,   0,    0,     0,   0 }
	};

	internal static CampaignClass Parse( string value, CampaignClass fallback ) => value switch
	{
		"TS1" => CampaignClass.Ts1, "TS2" => CampaignClass.Ts2,
		"CTS1" => CampaignClass.Cts1, "CTS2" => CampaignClass.Cts2,
		"TH" => CampaignClass.TerroristHostage, "CTH" => CampaignClass.CounterTerroristHostage,
		"TVIP" => CampaignClass.TerroristVip, "CTVIP" => CampaignClass.CounterTerroristVip,
		"CIV" => CampaignClass.Civilian, _ => fallback
	};

	internal static MonsterClass GoldSrcClass( CampaignClass group ) => group switch
	{
		CampaignClass.Cts1 or CampaignClass.Cts2 or CampaignClass.CounterTerroristVip => MonsterClass.PlayerAlly,
		CampaignClass.Ts1 or CampaignClass.Ts2 or CampaignClass.TerroristVip => MonsterClass.HumanMilitary,
		_ => MonsterClass.HumanPassive
	};

	internal static Relationship? Between( Npc npc, GameObject other )
	{
		if ( GroupOf( npc ) is not { } source ) return null;
		var target = GroupOf( other.GetComponentInParent<Npc>() );
		if ( target is null && Npc.ClassOf( other ) == MonsterClass.Player ) target = CampaignClass.Player;
		if ( target is null ) return null;

		return Dispositions[(int)source, (int)target.Value] switch
		{
			-2 => new Relationship( Disposition.Friendly ),
			1 => new Relationship( Disposition.Hostile, 1 ),
			2 => new Relationship( Disposition.Hostile, 2 ),
			_ => new Relationship( Disposition.Neutral )
		};
	}

	static CampaignClass? GroupOf( Npc npc ) => npc switch
	{
		CampaignSoldier soldier => soldier.CampaignGroup,
		CampaignGunship gunship => gunship.CampaignGroup,
		CampaignCivilian or CampaignHostage => CampaignClass.Bystander,
		_ => null
	};
}
