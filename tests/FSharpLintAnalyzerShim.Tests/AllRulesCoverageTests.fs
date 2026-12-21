/// In the SharedLintState collection: mutates the module-level loadedConfigs and
/// drives heavy FSharpChecker project typechecks, so it must not run in parallel
/// with the other cache-mutating or FCS-heavy modules.
[<Xunit.Collection("SharedLintState")>]
module FSharpLintAnalyzerShim.Tests.AllRulesCoverageTests

open System.IO
open Xunit
open Swensen.Unquote
open FSharpLint.Application
open FSharp.Analyzers.SDK
open FSharpLintAnalyzerShim.LintAnalyzer

/// Walk up from the test binary to find the repository root (where README.md lives).
let private repoRoot =
    let rec walkUp (dir: string) =
        if
            File.Exists(Path.Combine(dir, "README.md"))
            && File.Exists(Path.Combine(dir, "LintAnalyzer.fs"))
        then
            dir
        else
            let parent = Directory.GetParent(dir)

            if isNull parent then
                failwith "Could not locate repo root"
            else
                walkUp parent.FullName

    walkUp System.AppContext.BaseDirectory

let private sampleRoot = Path.Combine(repoRoot, "benchmarks", "SampleProject")
let private rulesDir = Path.Combine(sampleRoot, "Rules")
let private sampleConfig = Path.Combine(sampleRoot, "fsharplint.json")
let private sampleProject = Path.Combine(sampleRoot, "SampleProject.fsproj")

let private toolsPath =
    lazy (Ionide.ProjInfo.Init.init (System.IO.DirectoryInfo sampleRoot) None)

/// Lint the whole sample project in-process with the shim's config-discovery applied
/// to a representative source file. Returns Messages (shim-mapped from LintWarning).
let private lintSampleProjectViaShim () : Message list =
    let configParam, _ = getConfigParam (Path.Combine(rulesDir, "Naming.fs"))

    match
        Lint.lintProject
            { Lint.OptionalLintParameters.Default with
                Configuration = configParam }
            sampleProject
            toolsPath.Value
    with
    | LintResult.Success warnings -> warnings |> List.map mapWarning
    | LintResult.Failure failure -> failwith $"Lint failed on project: {failure.Description}"

let private lintFileViaShim (filePath: string) : Message list =
    let configParam, _ = getConfigParam filePath

    match
        Lint.lintFile
            { Lint.OptionalLintParameters.Default with
                Configuration = configParam }
            filePath
    with
    | LintResult.Success warnings -> warnings |> List.map mapWarning
    | LintResult.Failure failure -> failwith $"Lint failed on {filePath}: {failure.Description}"

/// The set of FL codes we expect the sample project to trigger (in aggregate).
/// This is the contract: if the shim drops one of these on the floor, the test fails.
let private expectedCodes =
    [ "FL0001" // TupleCommaSpacing
      "FL0004" // PatternMatchClausesOnNewLine
      "FL0006" // PatternMatchClauseIndentation
      "FL0008" // ModuleDeclSpacing
      "FL0010" // TypedItemSpacing
      "FL0011" // TypePrefixing
      "FL0013" // RecursiveAsyncFunction
      // Note: FL0014, FL0016-21, FL0034, FL0035, FL0086, FL0093 require full project
      // type-check resolution beyond what Lint.lintProject surfaces in this in-process
      // test (they all fire when run via the fsharp-analyzers CLI). See README rule-coverage
      // notes for the full split.
      "FL0022" // MaxLinesInLambdaFunction
      "FL0023" // MaxLinesInMatchLambdaFunction
      "FL0024" // MaxLinesInValue
      "FL0025" // MaxLinesInFunction
      "FL0026" // MaxLinesInMember
      "FL0030" // MaxLinesInRecord
      "FL0031" // MaxLinesInEnum
      "FL0032" // MaxLinesInUnion
      "FL0036" // InterfaceNames
      "FL0037" // ExceptionNames
      "FL0038" // TypeNames
      "FL0039" // RecordFieldNames
      "FL0040" // EnumCasesNames
      "FL0041" // UnionCasesNames
      "FL0043" // LiteralNames
      "FL0045" // MemberNames
      "FL0046" // ParameterNames
      "FL0047" // MeasureTypeNames
      "FL0048" // ActivePatternNames
      "FL0049" // PublicValuesNames
      "FL0051" // MaxNumberOfItemsInTuple
      "FL0052" // MaxNumberOfFunctionParameters
      "FL0053" // MaxNumberOfMembers
      "FL0054" // MaxNumberOfBooleanOperatorsInCondition
      "FL0055" // FavourIgnoreOverLetWild
      "FL0056" // WildcardNamedWithAsPattern
      "FL0057" // UselessBinding
      "FL0058" // TupleOfWildcards
      "FL0060" // MaxCharactersOnLine
      "FL0063" // TrailingNewLineInFile
      "FL0065" // Hints
      "FL0066" // NoPartialFunctions
      "FL0067" // PrivateValuesNames
      "FL0069" // GenericTypesNames
      "FL0070" // FavourTypedIgnore
      "FL0071" // CyclomaticComplexity
      "FL0072" // FailwithBadUsage
      "FL0073" // FavourReRaise
      "FL0075" // AvoidTooShortNames
      "FL0076" // FavourStaticEmptyFields
      "FL0077" // AvoidSinglePipeOperator
      "FL0079" // SuggestUseAutoProperty
      "FL0080" // UnnestedFunctionNames
      "FL0081" // NestedFunctionNames
      "FL0082" // UsedUnderscorePrefixedElements
      "FL0083" // UnneededRecKeyword
      "FL0085" // EnsureTailCallDiagnosticsInRecursiveFunctions
      "FL0087" // InterpolatedStringWithNoSubstitution
      "FL0088" // IndexerAccessorStyleConsistency
      "FL0089" // FavourSingleton
      "FL0092" ] // DisallowShadowing

[<Fact>]
let ``sample project exercises the documented rule coverage`` () =
    let messages = lintSampleProjectViaShim ()
    let allCodes = messages |> List.map (fun m -> m.Code) |> Set.ofList

    let missing = Set.difference (Set.ofList expectedCodes) allCodes

    if not (Set.isEmpty missing) then
        failwithf
            "Missing %d codes: %A\nObserved %d distinct codes (%d total warnings): %A"
            (Set.count missing)
            (missing |> Set.toList)
            (Set.count allCodes)
            (List.length messages)
            (allCodes |> Set.toList)

[<Fact>]
let ``Clean.fs produces zero warnings`` () =
    let cleanFile = Path.Combine(rulesDir, "Clean.fs")
    let messages = lintFileViaShim cleanFile
    test <@ messages |> List.isEmpty @>

[<Fact>]
let ``every sample file is loadable and lintable without Lint.Failure`` () =
    let ruleFiles = Directory.GetFiles(rulesDir, "*.fs")

    for file in ruleFiles do
        let configParam, _ = getConfigParam file

        match
            Lint.lintFile
                { Lint.OptionalLintParameters.Default with
                    Configuration = configParam }
                file
        with
        | LintResult.Success _ -> ()
        | LintResult.Failure failure -> failwithf "lint failed on %s: %s" file failure.Description

[<Fact>]
let ``shim config discovery finds sample fsharplint.json`` () =
    let sampleFile = Path.Combine(rulesDir, "Naming.fs")
    let _ = getConfigParam sampleFile
    // The discovered config is the one next to the file (sampleRoot).
    // We verify indirectly: linting with discovered config produces aggressive warnings
    // that wouldn't appear under the root repo's fsharplint.json.
    let messages = lintFileViaShim sampleFile
    let codes = messages |> List.map (fun m -> m.Code) |> Set.ofList
    // FL0075 (AvoidTooShortNames) is disabled in the repo root config but enabled in sample.
    test <@ codes.Contains "FL0075" @>
    // Keep sampleConfig referenced to avoid unused binding.
    test <@ File.Exists sampleConfig @>

open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text

/// Parse + type-check `filePath` and build a CliContext for invoking the [<CliAnalyzer>] directly.
let private buildCliContext (filePath: string) : CliContext =
    let checker = FSharpChecker.Create(keepAssemblyContents = true)
    let source = File.ReadAllText filePath
    let sourceText = SourceText.ofString source

    let projectOptions, _ =
        checker.GetProjectOptionsFromScript(filePath, sourceText, assumeDotNetFramework = false)
        |> Async.RunSynchronously

    let parseResults, checkAnswer =
        checker.ParseAndCheckFileInProject(filePath, 0, sourceText, projectOptions)
        |> Async.RunSynchronously

    let checkResults =
        match checkAnswer with
        | FSharpCheckFileAnswer.Succeeded r -> r
        | FSharpCheckFileAnswer.Aborted -> failwith "type check aborted"

    let projectResults =
        checker.ParseAndCheckProject projectOptions |> Async.RunSynchronously

    { FileName = filePath
      SourceText = sourceText
      ParseFileResults = parseResults
      CheckFileResults = checkResults
      TypedTree = checkResults.ImplementationFile
      CheckProjectResults = projectResults
      ProjectOptions = AnalyzerProjectOptions.BackgroundCompilerOptions projectOptions
      AnalyzerIgnoreRanges = Map.empty }

[<Fact>]
let ``lintAnalyzer [<CliAnalyzer>] entry point returns mapped warnings for a file with violations`` () =
    let sampleFile = Path.Combine(rulesDir, "Naming.fs")
    let ctx = buildCliContext sampleFile
    let messages = lintAnalyzer ctx |> Async.RunSynchronously
    let codes = messages |> List.map (fun m -> m.Code) |> Set.ofList
    // Naming.fs is rich in naming violations; pick a few stable ones to assert.
    test <@ codes.Contains "FL0036" @> // InterfaceNames
    test <@ codes.Contains "FL0075" @> // AvoidTooShortNames
    test <@ messages |> List.forall (fun m -> m.Severity = Severity.Warning) @>

[<Fact>]
let ``SDK loader registers the shim and runs its real naming diagnostic`` () =
    let context = buildCliContext (Path.Combine(rulesDir, "Naming.fs"))

    let directory =
        Path.Combine(Path.GetTempPath(), "shim-sdk-loader-" + System.Guid.NewGuid().ToString("N"))

    Directory.CreateDirectory directory |> ignore

    try
        File.Copy(
            Path.Combine(System.AppContext.BaseDirectory, "FSharpLintAnalyzerShim.dll"),
            Path.Combine(directory, "FSharpLintAnalyzerShim.dll")
        )

        let client = Client<CliAnalyzerAttribute, CliContext>()
        let loaded = client.LoadAnalyzers directory
        test <@ loaded.FailedAssemblies = 0 @>
        test <@ loaded.AnalyzerNames = [ "FSharpLint" ] @>

        let messages = client.RunAnalyzers context |> Async.RunSynchronously

        test
            <@
                messages
                |> List.exists (fun message -> message.Name = "FSharpLint" && message.Message.Code = "FL0036")
            @>

        test <@ messages |> List.forall (fun message -> message.Message.Code <> "FL0000") @>
    finally
        Directory.Delete(directory, true)

[<Fact>]
let ``lintAnalyzer returns FL0000 error message when config file is invalid`` () =
    let tempDir = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(tempDir) |> ignore

    try
        loadedConfigs.Clear()
        let configPath = Path.Combine(tempDir, "fsharplint.json")
        File.WriteAllText(configPath, "{}")
        let sourceFile = Path.Combine(tempDir, "Clean.fs")
        File.WriteAllText(sourceFile, "module Clean\n")
        let ctx = buildCliContext sourceFile

        // Swap the parsed config cached for this fsharplint.json (its digest kept, so it
        // is served) for one naming a malformed file, so lintParsedFile's own
        // Lint.getConfig fails, exercising the LintResult.Failure branch.
        lintAnalyzer ctx |> Async.RunSynchronously |> ignore
        let brokenConfigPath = Path.Combine(tempDir, "broken.json")
        File.WriteAllText(brokenConfigPath, "{ this is not valid json ")

        loadedConfigs.[configPath] <-
            { loadedConfigs.[configPath] with
                Loaded = (Lint.ConfigurationParam.FromFile brokenConfigPath, []) }

        let messages = lintAnalyzer ctx |> Async.RunSynchronously

        test <@ messages |> List.exists (fun m -> m.Code = "FL0000") @>

        // Internal lint failures must be visible in CI hosts, which suppress
        // Info/Hint diagnostics — so they surface as Warning.
        test
            <@
                messages
                |> List.exists (fun m -> m.Code = "FL0000" && m.Severity = Severity.Warning)
            @>
    finally
        loadedConfigs.Clear()
        Directory.Delete(tempDir, true)

[<Fact>]
let ``malformed fsharplint.json surfaces an immediate diagnostic naming the file and linting proceeds`` () =
    let tempDir = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"))

    Directory.CreateDirectory(tempDir) |> ignore

    try
        let configPath = Path.Combine(tempDir, "fsharplint.json")
        File.WriteAllText(configPath, "{ this is not valid json ")

        // A file with a violation FSharpLint's DEFAULT config catches (FL0036),
        // proving linting still runs after the config-load failure.
        let sourceFile = Path.Combine(tempDir, "Probe.fs")

        File.WriteAllText(
            sourceFile,
            "module Probe\n\ntype iMyInterface =\n    abstract member DoStuff: unit -> unit\n"
        )

        loadedConfigs.Clear()

        let ctx = buildCliContext sourceFile
        let messages = lintAnalyzer ctx |> Async.RunSynchronously

        // The config failure surfaces immediately as a Warning naming the offending file.
        test
            <@
                messages
                |> List.exists (fun m ->
                    m.Code = "FL0000"
                    && m.Severity = Severity.Warning
                    && m.Message.Contains(configPath))
            @>

        // Linting fell back to the default config instead of aborting the file.
        test <@ messages |> List.exists (fun m -> m.Code = "FL0036") @>
    finally
        loadedConfigs.Clear()
        Directory.Delete(tempDir, true)

[<Fact>]
let ``internal FSharpLint exception surfaces as an InternalError warning alongside other diagnostics`` () =
    let tempDir = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"))

    Directory.CreateDirectory(tempDir) |> ignore

    try
        // A malformed config contributes a diagnostic that must survive the lint failure.
        let configPath = Path.Combine(tempDir, "fsharplint.json")
        File.WriteAllText(configPath, "{ this is not valid json ")

        let sourceFile = Path.Combine(tempDir, "Probe.fs")

        File.WriteAllText(
            sourceFile,
            "module Probe\n\ntype iMyInterface =\n    abstract member DoStuff: unit -> unit\n"
        )

        loadedConfigs.Clear()

        // A host handing over source text that is out of sync with the parse tree (here:
        // empty) makes FSharpLint's rules index past the end of the line array. lint
        // catches that and reports it only through ReportLinterProgress(Failed), still
        // returning LintResult.Success.
        let ctx =
            { buildCliContext sourceFile with
                SourceText = SourceText.ofString "" }

        let messages = lintAnalyzer ctx |> Async.RunSynchronously

        let internalErrors =
            messages |> List.filter (fun m -> m.Type = "FSharpLint.InternalError")

        match internalErrors with
        | [ internalError ] ->
            test <@ internalError.Code = "FL0000" @>
            test <@ internalError.Severity = Severity.Warning @>
            test <@ internalError.Range = Range.range0 @>
            // "FSharpLint internal error: <ExceptionTypeName>: <message>"
            test <@ internalError.Message.StartsWith("FSharpLint internal error: ") @>
            test <@ internalError.Message.Contains("Exception: ") @>
        | other -> failwith $"expected exactly one FSharpLint.InternalError, got %A{other}"

        // The config diagnostic is still returned, ahead of the internal error.
        test <@ messages |> List.map (fun m -> m.Type) = [ "FSharpLint.ConfigError"; "FSharpLint.InternalError" ] @>

        test <@ messages.Head.Message.Contains(configPath) @>
    finally
        loadedConfigs.Clear()
        Directory.Delete(tempDir, true)

/// An interface-naming violation (FL0036) and a config enabling only that rule — the
/// smallest shape where "linted" and "not linted" are distinguishable.
let private interfaceViolation =
    "module Probe\n\ntype iMyInterface =\n    abstract member DoStuff: unit -> unit\n"

let private interfaceNamesConfig (enabled: bool) (ignoreFiles: string list) =
    let globs = ignoreFiles |> List.map (sprintf "\"%s\"") |> String.concat ", "

    $$"""{ "ignoreFiles": [ {{globs}} ],
  "interfaceNames": { "enabled": {{(if enabled then "true" else "false")}},
    "config": { "naming": "PascalCase", "underscores": "None", "prefix": "I" } } }"""

let private withTempTree (body: string -> unit) =
    let tempDir = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(Path.Combine(tempDir, "src", "Generated")) |> ignore

    try
        loadedConfigs.Clear()
        body tempDir
    finally
        loadedConfigs.Clear()
        Directory.Delete(tempDir, true)

let private fl0036 (messages: Message list) =
    messages |> List.filter (fun m -> m.Code = "FL0036")

[<Fact>]
let ``a file matched by ignoreFiles yields no findings`` () =
    withTempTree (fun root ->
        File.WriteAllText(
            Path.Combine(root, "fsharplint.json"),
            interfaceNamesConfig true [ "src/Generated/Types.fs" ]
        )

        let ignored = Path.Combine(root, "src", "Generated", "Types.fs")
        File.WriteAllText(ignored, interfaceViolation)

        let messages = lintAnalyzer (buildCliContext ignored) |> Async.RunSynchronously

        test <@ messages |> List.isEmpty @>)

[<Fact>]
let ``positive control: a sibling not matched by ignoreFiles is still linted`` () =
    withTempTree (fun root ->
        File.WriteAllText(
            Path.Combine(root, "fsharplint.json"),
            interfaceNamesConfig true [ "src/Generated/Types.fs" ]
        )

        let linted = Path.Combine(root, "src", "Generated", "Other.fs")
        File.WriteAllText(linted, interfaceViolation)

        let messages = lintAnalyzer (buildCliContext linted) |> Async.RunSynchronously

        test <@ not (List.isEmpty (fl0036 messages)) @>)

[<Fact>]
let ``an fsharplint.json edit between two lint calls in one process is seen by the second`` () =
    withTempTree (fun root ->
        let config = Path.Combine(root, "fsharplint.json")
        let source = Path.Combine(root, "src", "Probe.fs")
        File.WriteAllText(source, interfaceViolation)
        let ctx = buildCliContext source

        File.WriteAllText(config, interfaceNamesConfig true [])
        let before = lintAnalyzer ctx |> Async.RunSynchronously
        // Positive control: the first call ran under the enabling config.
        test <@ not (List.isEmpty (fl0036 before)) @>

        File.WriteAllText(config, interfaceNamesConfig false [])
        let after = lintAnalyzer ctx |> Async.RunSynchronously
        test <@ List.isEmpty (fl0036 after) @>)

[<Fact>]
let ``an ignoreFiles entry added between two lint calls is honoured by the second`` () =
    withTempTree (fun root ->
        let config = Path.Combine(root, "fsharplint.json")
        let source = Path.Combine(root, "src", "Generated", "Types.fs")
        File.WriteAllText(source, interfaceViolation)
        let ctx = buildCliContext source

        File.WriteAllText(config, interfaceNamesConfig true [])
        test <@ not (List.isEmpty (fl0036 (lintAnalyzer ctx |> Async.RunSynchronously))) @>

        File.WriteAllText(config, interfaceNamesConfig true [ "src/Generated/Types.fs" ])
        test <@ lintAnalyzer ctx |> Async.RunSynchronously |> List.isEmpty @>)

[<Fact>]
let ``deleting the fsharplint.json between two lint calls falls back to the default config`` () =
    withTempTree (fun root ->
        let config = Path.Combine(root, "fsharplint.json")
        let source = Path.Combine(root, "src", "Probe.fs")
        File.WriteAllText(source, interfaceViolation)
        let ctx = buildCliContext source

        File.WriteAllText(config, interfaceNamesConfig false [])
        // Control: the disabling config was in force for the first call.
        test <@ List.isEmpty (fl0036 (lintAnalyzer ctx |> Async.RunSynchronously)) @>

        File.Delete config
        // FSharpLint's default config enables InterfaceNames.
        test <@ not (List.isEmpty (fl0036 (lintAnalyzer ctx |> Async.RunSynchronously))) @>)

[<Fact>]
let ``a nearer fsharplint.json added between two lint calls is used by the second`` () =
    withTempTree (fun root ->
        let source = Path.Combine(root, "src", "Probe.fs")
        File.WriteAllText(source, interfaceViolation)
        let ctx = buildCliContext source

        File.WriteAllText(Path.Combine(root, "fsharplint.json"), interfaceNamesConfig true [])
        // Positive control: the first call ran under the enabling root config.
        test <@ not (List.isEmpty (fl0036 (lintAnalyzer ctx |> Async.RunSynchronously))) @>

        File.WriteAllText(Path.Combine(root, "src", "fsharplint.json"), interfaceNamesConfig false [])
        test <@ List.isEmpty (fl0036 (lintAnalyzer ctx |> Async.RunSynchronously)) @>)

[<Fact>]
let ``a malformed fsharplint.json, once fixed, stops reporting ConfigError without a restart`` () =
    withTempTree (fun root ->
        let config = Path.Combine(root, "fsharplint.json")
        let source = Path.Combine(root, "src", "Probe.fs")
        File.WriteAllText(source, interfaceViolation)
        let ctx = buildCliContext source

        let configErrors (messages: Message list) =
            messages |> List.filter (fun m -> m.Type = "FSharpLint.ConfigError")

        File.WriteAllText(config, "{ this is not valid json ")
        // Positive control: the malformed config was reported.
        test <@ not (List.isEmpty (configErrors (lintAnalyzer ctx |> Async.RunSynchronously))) @>

        File.WriteAllText(config, interfaceNamesConfig false [])
        let fixedRun = lintAnalyzer ctx |> Async.RunSynchronously
        test <@ List.isEmpty (configErrors fixedRun) @>
        // The fixed config, not the default, is in force: it disables FL0036.
        test <@ List.isEmpty (fl0036 fixedRun) @>)
