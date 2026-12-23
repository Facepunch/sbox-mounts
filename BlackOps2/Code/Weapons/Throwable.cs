namespace BlackOps2;

/// <summary>What players throw. The last one makes zombies forget about everyone.</summary>
public enum Throwable { Frag, Semtex, Monkey }

static class Throwables
{
	public static Throwable[] All => Enum.GetValues<Throwable>();
	/// <summary>The game's name for it.</summary>
	public static string NameOf( Throwable what ) => what switch { Throwable.Semtex => "sticky_grenade_zm", Throwable.Monkey => "cymbal_monkey_zm", _ => "frag_grenade_zm" };
	public static string IconOf( Throwable what ) => what switch { Throwable.Semtex => "hud_icon_sticky_grenade", Throwable.Monkey => "hud_cymbal_monkey", _ => "hud_grenadeicon" };
	/// <summary>How it looks on a wall or in the mystery box.</summary>
	public static string ModelOf( Throwable what ) => what switch { Throwable.Semtex => "t6_wpn_grenade_semtex_world", Throwable.Monkey => MonkeyRig.ModelName, _ => "t6_wpn_grenade_frag_world" };
	public static bool Has( string name ) => All.Any( x => NameOf( x ) == name );
	public static int MostOf( Throwable what ) => what == Throwable.Monkey ? 3 : 4;
}
