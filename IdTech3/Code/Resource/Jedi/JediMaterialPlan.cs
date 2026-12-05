using IdTech3.Formats;

namespace IdTech3.jedi;

public sealed class JediMaterialPlan
{
	public string ShaderName
	{
		get; init;
	}
	public string Source
	{
		get; init;
	}
	public string TexturePath
	{
		get; set;
	}
	public ShaderStage Stage
	{
		get; init;
	}
	public int Cull
	{
		get; set;
	} // 0 normal, 1 two-sided, 2 inverse culling
	public int Blend
	{
		get; set;
	} // 0 opaque, 1 alpha, 2 additive, 3 alpha-additive
	public int AlphaTest
	{
		get; set;
	} // 0 none, 1 GT0, 2 LT128, 3 GE128, 4 GE192
	public bool Lit
	{
		get; set;
	}
	public bool Clamp
	{
		get; set;
	}
	public bool DepthWrite
	{
		get; set;
	}
	public Vector4 Tint { get; set; } = new( 1, 1, 1, 1 );
	public List<string> Limitations { get; } = new();
}
