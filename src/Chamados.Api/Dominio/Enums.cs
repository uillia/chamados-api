// NAMESPACE organiza os tipos e evita conflitos de nomes. Com ponto e vírgula no final, vale para o
// arquivo inteiro (file-scoped namespace), sem precisar de chaves.
namespace Chamados.Api.Dominio;

// ENUM é um tipo com uma lista fixa de valores. Por dentro, eles são números que começam em 0
// (Solicitante = 0, Tecnico = 1...). Nesta API, aparecem como texto no JSON (Program.cs). No banco,
// também são texto, mas com outros nomes (ConversorPerfil.cs).
//
// Comentários com três barras (///) são documentação XML: aparecem no editor ao passar o mouse.
// Nos contratos e nos enums, também aparecem no Swagger. Por isso, as explicações de estudo usam só
// duas barras (//).
/// <summary>Perfil de acesso: Solicitante, Tecnico ou Gestor.</summary>
public enum Perfil { Solicitante, Tecnico, Gestor }
