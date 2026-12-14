namespace IdTech3.jedi;

public sealed class JediAcademyMount : JediMount
{
	public override string Ident => "jediacademy";
	public override string Title => "Star Wars Jedi Knight: Jedi Academy";
	protected override long AppId => 6020;
}

public sealed class JediOutcastMount : JediMount
{
	public override string Ident => "jk2";
	public override string Title => "Star Wars Jedi Knight II: Jedi Outcast";
	protected override long AppId => 6030;
}
