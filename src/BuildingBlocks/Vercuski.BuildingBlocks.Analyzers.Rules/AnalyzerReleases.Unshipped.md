; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
VBB1001 | Architecture | Warning | ReferenceAnalyzer: layer depends on an outer layer
VBB1002 | Architecture | Warning | ReferenceAnalyzer: layer uses a forbidden namespace
VBB1003 | Architecture | Warning | ReferenceAnalyzer: slice references another slice
VBB1004 | Architecture | Warning | TypeRulesAnalyzer: type must be sealed
VBB1005 | Architecture | Warning | TypeRulesAnalyzer: type is outside its required namespace
VBB1006 | Naming | Warning | TypeRulesAnalyzer: type name lacks its required suffix
VBB1007 | Architecture | Warning | TypeRulesAnalyzer: handler does not depend on a port
