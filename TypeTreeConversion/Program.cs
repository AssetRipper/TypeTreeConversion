using AssetsTools.NET;
using AssetsTools.NET.Extra;
using System.CommandLine;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TypeTreeConversion;

public static class Program
{
	public static event Action<FieldConverterRegistry>? RegisterFieldConverters;
	public static event Action<TypeTreeReplacerRegistry>? RegisterTypeTreeReplacers;

	static int Main(string[] args)
	{
		RootCommand rootCommand = new() { Description = "TypeTree Conversion" };

		Option<FileInfo?> inputOption = new("--input", "-i") { Description = "The input SerializedFile with non-standard type trees." };
		Option<FileInfo?> outputOption = new("--output", "-o") { Description = "The output SerializedFile with global Unity type trees." };
		Option<FileInfo?> sourceTypeTreeJsonOption = new("--source-type-tree-json") { Description = "The type tree JSON for the input file." };
		Option<FileInfo?> sourceTpkOption = new("--source-tpk") { Description = "The type tree TPK for the input file." };
		Option<FileInfo?> targetTpkOption = new("--target-tpk") { Description = "The target tpk file, available at https://github.com/AssetRipper/Tpk" };
		Option<List<FileInfo?>?> pluginOption = new("--plugin") { Description = "A plugin to be loaded." };
		rootCommand.Add(inputOption);
		rootCommand.Add(outputOption);
		rootCommand.Add(sourceTypeTreeJsonOption);
		rootCommand.Add(sourceTpkOption);
		rootCommand.Add(targetTpkOption);
		rootCommand.Add(pluginOption);

		rootCommand.SetAction(parseResult =>
		{
			FileInfo? input = parseResult.GetValue(inputOption);
			FileInfo? output = parseResult.GetValue(outputOption);
			FileInfo? sourceTypeTreeJson = parseResult.GetValue(sourceTypeTreeJsonOption);
			FileInfo? sourceTpk = parseResult.GetValue(sourceTpkOption);
			FileInfo? tpk = parseResult.GetValue(targetTpkOption);
			List<FileInfo?>? pluginList = parseResult.GetValue(pluginOption);
			ValidateArguments(input, output, sourceTypeTreeJson, sourceTpk, tpk, pluginList);
			LoadPlugins(pluginList);
			Run(input.FullName, output.FullName, sourceTypeTreeJson?.FullName, sourceTpk?.FullName, tpk.FullName);
		});

		return rootCommand.Parse(args).Invoke(new InvocationConfiguration
		{
#if DEBUG
			EnableDefaultExceptionHandler = false,
#endif
		});
	}

	private static void Run(string inputPath, string outputPath, string? sourceTypeTreeJsonPath, string? sourceTpkPath, string targetTpkPath)
	{
		AssetsManager manager = new();
		using Stream sourcePackage = sourceTypeTreeJsonPath is not null
			? new MemoryStream(TpkCreator.ConvertJsonToTpk(sourceTypeTreeJsonPath))
			: File.OpenRead(sourceTpkPath!);
		manager.LoadClassPackage(sourcePackage);
		AssetsFileInstance file = manager.LoadAssetsFile(inputPath, false);
		ClassDatabaseFile sourceClassDatabase = manager.LoadClassDatabaseFromPackage(file.file.Metadata.UnityVersion);
		SerializeFile serializeFile = new(file, manager);

		ClassPackageFile tpk = new();
		tpk.Read(targetTpkPath);
		ClassDatabaseFile destinationClassDatabase = tpk.GetClassDatabase(file.file.Metadata.UnityVersion);

		FieldConverterRegistry registry = new(sourceClassDatabase, destinationClassDatabase);
		RegisterFieldConverters?.Invoke(registry);

		foreach (UnityAsset asset in serializeFile.Assets)
		{
			FieldConverter converter = registry.GetConverter(asset.TypeID);
			converter.Convert(asset);
		}

		TypeTreeReplacerRegistry replacerRegistry = new(sourceClassDatabase, destinationClassDatabase);
		RegisterTypeTreeReplacers?.Invoke(replacerRegistry);

		for (int i = 0; i < file.file.Metadata.TypeTreeTypes.Count; i++)
		{
			TypeTreeType original = file.file.Metadata.TypeTreeTypes[i];
			TypeTreeReplacer replacer = replacerRegistry.GetReplacer(original.TypeId);
			file.file.Metadata.TypeTreeTypes[i] = replacer.Replace(original);
		}

		file.Write(outputPath);

		Console.WriteLine("Done!");
	}

	private static void LoadPlugins(List<FileInfo?>? pluginList)
	{
		if (pluginList is not null)
		{
			foreach (FileInfo? plugin in pluginList)
			{
				Assembly assembly = Assembly.LoadFrom(plugin!.FullName);
				foreach (RegisterPluginAttribute attribute in assembly.GetCustomAttributes<RegisterPluginAttribute>())
				{
					attribute.CreateInstance();
				}
			}
		}
	}

	private static void ValidateArguments([NotNull] FileInfo? input, [NotNull] FileInfo? output, FileInfo? sourceTypeTreeJson, FileInfo? sourceTpk, [NotNull] FileInfo? targetTpk, List<FileInfo?>? pluginList)
	{
		ArgumentNullException.ThrowIfNull(input);
		ArgumentNullException.ThrowIfNull(output);
		ArgumentNullException.ThrowIfNull(targetTpk);
		if ((sourceTypeTreeJson is null) == (sourceTpk is null))
		{
			throw new ArgumentException("Specify exactly one of --source-type-tree-json or --source-tpk.");
		}
		ThrowIfNotExists(input);
		ThrowIfNotExists((sourceTypeTreeJson ?? sourceTpk)!);
		ThrowIfNotExists(targetTpk);
		if (pluginList is not null)
		{
			foreach (FileInfo? plugin in pluginList)
			{
				ArgumentNullException.ThrowIfNull(plugin);
				ThrowIfNotExists(plugin);
			}
		}
	}

	private static void ThrowIfNotExists(FileInfo file, [CallerArgumentExpression(nameof(file))] string? paramName = null)
	{
		if (!file.Exists)
		{
			throw new ArgumentException($"File {file.FullName} does not exist.", paramName);
		}
	}

	private static void Write(this AssetsFileInstance file, string path)
	{
		using FileStream stream = File.Create(path);
		AssetsFileWriter writer = new(stream);
		file.file.Write(writer);
	}
}
