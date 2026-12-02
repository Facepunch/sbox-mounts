namespace Source1.Bgt;

[Library]
public static class Characters
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		foreach ( var (id, title) in new[] { ("surfer", "Surfer"), ("goth", "Goth"), ("beachbabe", "Beachbabe"), ("bunnygirl", "Bunnygirl"),
			("showgirl", "Showgirl"), ("killer", "Clown"), ("gambler", "Gambler"), ("stoner", "Stoner") } )
			yield return Actor( id, $"The {title}", $"models/player/{id}/{id}.mdl", "Stand_BARE_HANDS", id );

		for ( int i = 1; i <= 5; i++ )
			yield return Actor( $"guard{i}", $"Security Guard {i}", $"models/npc/guards/guard{i}.mdl", "Idle", "Guard" );

		yield return Actor( "director", "The Director", "models/npc/director/director.mdl", "charwait", null );
	}

	static EntityDefinition Actor( string id, string title, string model, string idle, string voice ) =>
		new( "bgt", EntityKind.Npc, id, title, model, idle )
		{
			Build = p =>
			{
				var npc = p.Npc<Character>();
				npc.Idle = idle;
				npc.Move = voice == "Guard" ? "Walk" : "Walk_BARE_HANDS";
				npc.Voice = voice;
				npc.Attack = null;
				npc.Passive = true;
				npc.MoveSpeed = 100;
				npc.Health = npc.MaxHealth = 100;
				if ( voice is null ) npc.Locomotion = CreatureNpc.Locomotions.Stationary;
				else
				{
					p.Root.AddComponent<RestrainedPose>();
					p.Navigation( radius: 16, height: 72, walk: 100, run: 220, opensDoors: true );
					p.Root.GetComponent<Rigidbody>( true ).MotionEnabled = true;
				}
				if ( voice == "Guard" )
					p.Root.GetComponent<ActorFace>( true ).PhonemeFile = $"npc/guards/{id}/phonemes/phonemes";
				p.Box( 32, 72 );
			}
		};
}
