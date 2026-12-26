using System.IO;
using System.Text;

namespace DXDecompiler.DX9Shader
{
	public class DecompileWriter
	{
		public int Indent;
		StringBuilder Writer;
		protected void WriteIndent()
		{
			Writer.Append(new string(' ', Indent * 4));
		}
		protected void WriteLine()
		{
			Writer.AppendLine();
		}
		protected void WriteLine(string value)
		{
			Writer.AppendLine(value);
		}

		protected void WriteLine(string format, params object[] args)
		{
			Writer.AppendFormat(format, args).AppendLine();
		}
		protected void Write(string value)
		{
			Writer.Append(value);
		}
		protected void Write(string format, params object[] args)
		{
			Writer.AppendFormat(format, args);
		}
		protected virtual void Write()
		{

		}
		public string Decompile()
		{
			Writer = new StringBuilder();
			Write();
			return Writer.ToString();
		}
	}
}
