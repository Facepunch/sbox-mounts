using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Dead Security Guard" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_barney_dead", "barney", MonsterClass.HumanPassive, 20, 0, 0, 0, Mount = "bhl" )]
public sealed class BrutalGuardCorpse : BrutalPosedCorpse
{
	public enum Position { Back, Side, Stomach }

	[Property] public Position Pose { get; set; }
	internal override string PoseName => Pose switch
	{
		Position.Side => "lying_on_side",
		Position.Stomach => "lying_on_stomach",
		_ => "lying_on_back"
	};

	internal void ApplyMapProperties( Bsp.Entity entity ) => Pose = (Position)entity.GetInt( "pose" );

	internal override void SetBody()
	{
		var random = AppearanceRandom();
		var helmet = random.Next( 2 );
		var head = 0;
		if ( random.Next( 101 ) < 30 && random.Next( 2 ) == 0 )
		{
			if ( random.Next( 2 ) == 0 ) head = random.Next( 2 );
			else
			{
				head = random.Next( 2, 4 );
				helmet = 1;
			}
		}

		Renderer.SetBodyGroup( "head", head );
		Renderer.SetBodyGroup( "helmet", helmet );
		Renderer.SetBodyGroup( "weapon", 0 );
		SetWounds( random );

		var skin = random.Next( 7 );
		if ( random.Next( 101 ) < 90 && head < 2 && skin != 3 ) skin += skin < 3 ? 7 : 6;
		Renderer.MaterialGroup = $"Skin {skin}";
		if ( GetComponent<CorpseDamage>() is { } damage ) damage.HasHeadGib = head != 3;
	}
}
