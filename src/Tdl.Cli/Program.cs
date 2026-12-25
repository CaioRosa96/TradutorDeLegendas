using System.Text;
using Tdl.Cli;

Console.OutputEncoding = new UTF8Encoding(false);
var runner = new CliRunner();
return await runner.ExecutarAsync(args);
