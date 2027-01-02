// Type-checks the React front end once for each resource name, for ResourceNameWarningTests.
//   node resource-names.mjs <react app directory> <name>...
// Each name, and each keyword of the app's own TypeScript, takes the place of Widget in the contents
// and the file names under src/, as the scaffolding does. Nothing is written to disk. Prints
// { keywords: [name], errors: { name: first error } }.
import { readdirSync, readFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { join, resolve } from 'node:path'

const slashes = (path) => path.replaceAll('\\', '/')
const app = slashes(resolve(process.argv[2]))
const src = `${app}/src/`
const ts = createRequire(`${app}/package.json`)('typescript')

const config = ts.getParsedCommandLineOfConfigFile(`${app}/tsconfig.app.json`, {}, {
  ...ts.sys,
  onUnRecoverableConfigFileDiagnostic: (d) => {
    throw new Error(ts.flattenDiagnosticMessageText(d.messageText, '\n'))
  },
})
const roots = config.fileNames.map(slashes)
const sources = readdirSync(src, { recursive: true, withFileTypes: true })
  .filter((entry) => entry.isFile())
  .map((entry) => slashes(join(entry.parentPath, entry.name)))
  .map((path) => [path, readFileSync(path, 'utf8')])

// Shared by every check, so the libraries are parsed once.
const parsed = new Map()

function firstError(name) {
  const rename = (text) => text.replaceAll('Widget', name).replaceAll('widget', name.toLowerCase())
  const renamePath = (path) => src + rename(path.slice(src.length))
  const files = new Map(sources.map(([path, text]) => [renamePath(path), rename(text)]))

  const host = ts.createCompilerHost(config.options)
  const { fileExists, readFile, directoryExists } = host
  host.fileExists = (path) => (slashes(path).startsWith(src) ? files.has(slashes(path)) : fileExists(path))
  host.readFile = (path) => files.get(slashes(path)) ?? readFile(path)
  host.directoryExists = (path) => slashes(path).startsWith(src) || directoryExists(path)
  host.getSourceFile = (path, options) => {
    const text = files.get(slashes(path))
    const key = text === undefined ? path : `${path}\n${text}`
    if (!parsed.has(key)) {
      const content = text ?? readFile(path)
      parsed.set(key, content === undefined ? undefined : ts.createSourceFile(path, content, options))
    }
    return parsed.get(key)
  }

  const program = ts.createProgram({ rootNames: roots.map(renamePath), options: config.options, host })
  const own = program.getSourceFiles().filter((file) => files.has(slashes(file.fileName)))
  const errorIn = (diagnostics) => diagnostics.find((d) => d.category === ts.DiagnosticCategory.Error)
  let error = errorIn(program.getOptionsDiagnostics()) ?? errorIn(program.getGlobalDiagnostics())
  for (const file of own) error ??= errorIn(program.getSyntacticDiagnostics(file))
  for (const file of own) error ??= errorIn(program.getSemanticDiagnostics(file))
  if (!error) return undefined

  const message = `TS${error.code}: ${ts.flattenDiagnosticMessageText(error.messageText, ' ')}`
  if (!error.file) return message
  const line = error.file.getLineAndCharacterOfPosition(error.start).line + 1
  return `${slashes(error.file.fileName).slice(app.length + 1)}(${line}): ${message}`
}

const keywords = []
for (let kind = ts.SyntaxKind.FirstKeyword; kind <= ts.SyntaxKind.LastKeyword; kind++) {
  const keyword = ts.tokenToString(kind)
  keywords.push(keyword[0].toUpperCase() + keyword.slice(1))
}

const errors = {}
for (const name of new Set([...keywords, ...process.argv.slice(3)])) {
  const error = firstError(name)
  if (error) errors[name] = error
}

console.log(JSON.stringify({ keywords, errors }, null, 1))
