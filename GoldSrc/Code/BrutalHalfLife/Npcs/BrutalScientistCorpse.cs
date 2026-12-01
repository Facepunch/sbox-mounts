using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Dead Scientist" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_scientist_dead", "scientist", MonsterClass.HumanPassive, 17, 0, 0, 0, Mount = "bhl" )]
public sealed class BrutalScientistCorpse : BrutalPosedCorpse
{
	public enum Position { Back, Stomach, Sitting, Hanging, TableOne, TableTwo, TableThree, Wall }
	[Property] public Position Pose { get; set; }
	[Property, Range( -1, 3 )] public int Head { get; set; } = -1;
	[Property, Hide] public bool LegDown { get; set; }

	internal override string PoseName => LegDown ? "lying_on_back_legdown" : Pose switch
	{
		Position.Stomach => "lying_on_stomach",
		Position.Sitting => "dead_sitting",
		Position.Hanging => "hanging_idle",
		Position.TableOne => "dead_table1",
		Position.TableTwo => "dead_table2",
		Position.TableThree => "dead_table3",
		Position.Wall => "wallpose",
		_ => "lying_on_back"
	};

	internal void ApplyMapProperties( Bsp.Entity entity )
	{
		Pose = (Position)entity.GetInt( "pose" );
		Head = entity.GetInt( "body", -1 );
		// Spawn normally reads pose, with an explicit exception for studio sequence 157.
		LegDown = entity.GetInt( "sequence" ) == 157;
	}

	internal override void SetBody()
	{
		var random = AppearanceRandom();
		var family = Head is >= 0 and < 4 ? Head : random.Next( 4 );
		var head = family switch
		{
			1 => random.Next( 4, 6 ),
			2 when Head == 2 => random.Next( 13, 19 ),
			2 => random.Next( 7, 9 ),
			3 => random.Next( 10, 12 ),
			_ => random.Next( 0, 2 )
		};
		if ( head >= 18 ) head = 0;
		Renderer.SetBodyGroup( "head", head );
		Renderer.SetBodyGroup( "needle", family == 0 && random.Next( 4 ) == 0 ? 0 : 1 );
		Renderer.MaterialGroup = $"Skin {(family == 2 ? random.Next( 7, 9 ) : random.Next( 7 ))}";
		SetWounds( random );

		if ( GetComponent<CorpseDamage>() is { } damage )
		{
			damage.HasHeadGib = head is not (3 or 17);
			damage.HeadGibVariant = head switch
			{
				4 or 5 or 6 or 14 => 26,
				7 or 8 or 9 or 15 => 27,
				10 or 11 or 12 or 16 => 28,
				_ => 20
			};
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Pose is Position.Wall or Position.Hanging && !LegDown ) return;
		base.OnFixedUpdate();
	}

	public void BreakApart()
	{
		if ( !Networking.IsHost || GetComponent<CorpseDamage>() is not IDamageable corpse ) return;
		var damage = new DamageInfo( 1000, GameObject, GameObject ) { Origin = WorldPosition, Position = WorldPosition };
		damage.Tags.Add( "crush" );
		corpse.OnDamage( damage );
	}
}
