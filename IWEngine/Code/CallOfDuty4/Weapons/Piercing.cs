namespace IWEngine.CallOfDuty4;

/// <summary>Bullets that go through things, by the game's own table of how deep each sort gets into every kind of ground.</summary>
static class Piercing
{
	public const string File = "info/bullet_penetration_mp";
	const int MostWalls = 5;
	/// <summary>How thick a body counts, how deep things are that are only a sheet, and what's too weak to matter.</summary>
	const float BodyDepth = 12, SheetDepth = 60, LeastPower = 0.05f;

	static string _source;
	static Dictionary<string, float> _depths = [];

	static float DepthOf( GameMount mount, GunKind kind, string ground )
	{
		if ( mount.PierceTable != _source )
		{
			_source = mount.PierceTable;
			var words = (_source ?? "").Split( '\\' );
			_depths = Enumerable.Range( 0, Math.Max( 0, (words.Length - 1) / 2 ) ).Select( x => (words[1 + x * 2], words[2 + x * 2]) ).GroupBy( x => x.Item1 ).ToDictionary( x => x.Key, x => x.First().Item2.ToFloat() );
		}
		var size = kind.Weapon.Pierces switch { 1 => "small", 2 => "medium", 3 => "large", _ => null };
		return size is null ? 0 : _depths.GetValueOrDefault( $"{size}_{ground}" );
	}

	/// <summary>Everything that a bullet hits on its way, with how much is left of it and how far it flew.</summary>
	/// <param name="trace">Looks from one place to another.</param>
	public static List<(SceneTraceResult Hit, float Power, float Far)> Follow( GameMount mount, GunKind kind, bool deep, Ray ray, float range, Func<Vector3, Vector3, SceneTrace> trace )
	{
		var all = new List<(SceneTraceResult, float, float)>();
		var (from, way, power, far) = (ray.Position, ray.Forward, 1f, 0f);
		GameObject passed = null;
		for ( int i = 0; i <= MostWalls && far < range; i++ )
		{
			var look = trace( from, from + way * (range - far) );
			if ( passed.IsValid() ) look = look.IgnoreGameObjectHierarchy( passed );
			var hit = look.Run();
			far += hit.Distance;
			all.Add( (hit, power, far) );
			if ( !hit.Hit || !hit.GameObject.IsValid() || hit.StartedSolid ) break;
			bool flesh = GunHit.IsFlesh( hit.GameObject, hit.Surface );
			float depth = DepthOf( mount, kind, flesh ? "flesh" : Ground.Of( hit.Surface ) ) * (deep ? Perks.DepthMore : 1), thick = BodyDepth;
			if ( depth <= 0 ) break;
			if ( flesh ) passed = hit.GameObject.Root;
			else
			{
				// From the other side back to here
				var back = trace( hit.EndPosition + way * depth, hit.EndPosition ).Run();
				float through = back.EndPosition.Distance( hit.EndPosition );
				if ( back.Hit && !back.StartedSolid && through > 0.1f && Vector3.Dot( back.Normal, way ) > 0 ) thick = through;
				else if ( depth >= SheetDepth ) thick = 1;
				else break;
			}
			power *= 1 - thick / depth;
			if ( power < LeastPower ) break;
			far += thick;
			from = hit.EndPosition + way * (thick + 0.2f);
		}
		return all;
	}
}
