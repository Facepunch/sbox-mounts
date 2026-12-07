using GoldSrc.HalfLife;

namespace GoldSrc.HalfLifeMMod;

[Title( "Dead Body" ), Category( "Half-Life: MMod" )]
[NpcDefinition( "monster_deadbodies", "dead_bodies", MonsterClass.None, 8, 12, 8, 0, Mount = "hl1mmod" )]
public sealed class MModDeadBody : PosedCorpse
{
	[Property, Range( 0, 15 )] public int Body { get; set; }

	internal override string PoseName => "idle1";

	internal override void ConfigureMapEntity( Bsp.Entity entity )
	{
		Body = entity.GetInt( "body" );
		SetBody();
	}

	internal override void SetBody()
	{
		Renderer.SetBodyGroup( "bodies", System.Math.Clamp( Body, 0, 15 ) );
		if ( GetComponent<CorpseDamage>( true ) is not { } damage ) return;
		damage.Human = Body is >= 3 and <= 12;
		damage.Blood = damage.Human ? Npc.BloodColor.Red : Npc.BloodColor.Yellow;
	}
}
