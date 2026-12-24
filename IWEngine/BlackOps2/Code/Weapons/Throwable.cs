namespace BlackOps2;

/// <summary>What players throw or put down. Monkey Bombs make zombies forget about everyone, and Claymores wait for them.</summary>
public enum Throwable { Frag, Semtex, Monkey, Claymore }

static class Throwables
{
	public static Throwable[] All => Enum.GetValues<Throwable>();
	/// <summary>The game's name for it.</summary>
	public static string NameOf( Throwable what ) => what switch { Throwable.Semtex => "sticky_grenade_zm", Throwable.Monkey => "cymbal_monkey_zm", Throwable.Claymore => "claymore_zm", _ => "frag_grenade_zm" };
	public static string IconOf( Throwable what ) => what switch { Throwable.Semtex => "hud_icon_sticky_grenade", Throwable.Monkey => "hud_cymbal_monkey", Throwable.Claymore => "hud_icon_claymore_256", _ => "hud_grenadeicon" };
	/// <summary>How it looks on a wall or in the mystery box.</summary>
	public static string ModelOf( Throwable what ) => what switch { Throwable.Semtex => "t6_wpn_grenade_semtex_world", Throwable.Monkey => MonkeyRig.ModelName, Throwable.Claymore => "t6_wpn_claymore_world", _ => "t6_wpn_grenade_frag_world" };
	public static bool Has( string name ) => All.Any( x => NameOf( x ) == name );
	public static int MostOf( Throwable what ) => what switch { Throwable.Monkey => 3, Throwable.Claymore => 2, _ => 4 };
}
