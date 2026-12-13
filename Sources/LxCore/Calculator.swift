import Foundation

/// Evaluates arithmetic typed into the launcher: `+ - * / % ^`, parentheses, `pi`, `e` and
/// a few functions (`sqrt(2)`). Only queries that actually compute something match, so a
/// bare number or a name like "1Password" does not; a leading `=` forces it (`=pi`).
public enum Calculator {
  /// The value of `query`, or nil when it is not a complete computation or not finite.
  public static func evaluate(_ query: String) -> Double? {
    var text = Substring(query.trimmingCharacters(in: .whitespaces))
    let forced = text.hasPrefix("=")
    if forced { text = text.dropFirst() }
    var parser = Parser(text: text)
    guard let value = parser.parse(), forced || parser.computed, value.isFinite else {
      return nil
    }
    return value
  }

  /// Whole numbers without a fraction, everything else to ten significant digits.
  public static func format(_ value: Double) -> String {
    if value == value.rounded(), abs(value) < 1e15 {
      return String(Int64(value))
    }
    return String(format: "%.10g", value)
  }

  static let constants: [String: Double] = ["pi": .pi, "e": M_E]
  static let functions: [String: @Sendable (Double) -> Double] = [
    "sqrt": { $0.squareRoot() }, "abs": { Swift.abs($0) }, "round": { $0.rounded() },
    "floor": { $0.rounded(.down) }, "ceil": { $0.rounded(.up) },
    "ln": { Foundation.log($0) }, "log": { Foundation.log10($0) },
    "sin": { Foundation.sin($0) }, "cos": { Foundation.cos($0) }, "tan": { Foundation.tan($0) },
    "asin": { Foundation.asin($0) }, "acos": { Foundation.acos($0) },
    "atan": { Foundation.atan($0) }, "arcsin": { Foundation.asin($0) },
    "arccos": { Foundation.acos($0) }, "arctan": { Foundation.atan($0) },
  ]

  /// Recursive descent over the grammar, lowest precedence first:
  ///
  ///     sum     = product (("+" | "-") product)*
  ///     product = unary (("*" | "/" | "%") unary)*
  ///     unary   = ("-" | "+") unary | power
  ///     power   = atom ("^" unary)?
  ///     atom    = number | "(" sum ")" | constant | function "(" sum ")"
  struct Parser {
    var text: Substring
    /// Set once an operator or function is applied.
    var computed = false

    mutating func parse() -> Double? {
      guard let value = sum() else { return nil }
      skipSpace()
      return text.isEmpty ? value : nil
    }

    private mutating func sum() -> Double? {
      guard var value = product() else { return nil }
      while let op = take("+", "-") {
        guard let rhs = product() else { return nil }
        value = op == "+" ? value + rhs : value - rhs
        computed = true
      }
      return value
    }

    private mutating func product() -> Double? {
      guard var value = unary() else { return nil }
      while let op = take("*", "/", "%", "×", "÷") {
        guard let rhs = unary() else { return nil }
        switch op {
        case "*", "×": value *= rhs
        case "/", "÷": value /= rhs
        default: value = value.truncatingRemainder(dividingBy: rhs)
        }
        computed = true
      }
      return value
    }

    private mutating func unary() -> Double? {
      if let op = take("-", "+") {
        guard let value = unary() else { return nil }
        return op == "-" ? -value : value
      }
      return power()
    }

    private mutating func power() -> Double? {
      guard let base = atom() else { return nil }
      guard take("^") != nil else { return base }
      guard let exponent = unary() else { return nil }
      computed = true
      return pow(base, exponent)
    }

    private mutating func atom() -> Double? {
      skipSpace()
      if take("(") != nil {
        guard let value = sum(), take(")") != nil else { return nil }
        return value
      }
      if let first = text.first, first.isNumber || first == "." {
        let digits = text.prefix { $0.isASCII && ($0.isNumber || $0 == ".") }
        text = text.dropFirst(digits.count)
        return Double(digits)
      }
      let name = text.prefix { $0.isASCII && $0.isLetter }.lowercased()
      guard !name.isEmpty else { return nil }
      text = text.dropFirst(name.count)
      if let constant = Calculator.constants[name] { return constant }
      guard let function = Calculator.functions[name], take("(") != nil,
        let argument = sum(), take(")") != nil
      else { return nil }
      computed = true
      return function(argument)
    }

    /// Consumes the next non-space character if it is one of `options`.
    private mutating func take(_ options: Character...) -> Character? {
      skipSpace()
      guard let next = text.first, options.contains(next) else { return nil }
      text = text.dropFirst()
      return next
    }

    private mutating func skipSpace() {
      text = text.drop { $0 == " " }
    }
  }
}
