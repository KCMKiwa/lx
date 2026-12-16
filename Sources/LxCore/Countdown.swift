import Foundation

/// A timer typed in the launcher, like `10m tea`, or an alarm like `14:30 tea`.
public struct TimerSpec: Equatable, Sendable {
  /// For an alarm, the seconds left as of parsing.
  public let seconds: Int
  public let label: String
  /// When an alarm goes off; nil for a plain timer.
  public let until: Date?

  public init(seconds: Int, label: String, until: Date? = nil) {
    self.seconds = seconds
    self.label = label
    self.until = until
  }
}

public enum Countdown {
  private static let units: [String: Int] = [
    "h": 3600, "hr": 3600, "hrs": 3600, "hour": 3600, "hours": 3600,
    "m": 60, "min": 60, "mins": 60, "minute": 60, "minutes": 60,
    "s": 1, "sec": 1, "secs": 1, "second": 1, "seconds": 1,
  ]

  /// Reads a duration from the start of `text` and takes the rest as the label: `10m tea`,
  /// `1h30m`, `1h 30m`, `10 min`, `1.5h`. A bare number means minutes, or the next smaller
  /// unit after one, so `1h30` and `1m 30` work too. nil without a duration of at least 1s,
  /// or with one of 1e15 s (31 million years) or more.
  /// A time of day instead, like `14:30`, `2pm`, `2:30 pm` or `at 7am`, makes an alarm for
  /// its next occurrence after `now`.
  public static func parse(
    _ text: String, now: Date = Date(), calendar: Calendar = .current
  ) -> TimerSpec? {
    let words = text.split(whereSeparator: \.isWhitespace)
    if let alarm = alarm(words, text: text, now: now, calendar: calendar) { return alarm }
    var total = 0.0
    var bare = 60
    var index = 0
    while index < words.count {
      var word = String(words[index])
      var used = 1
      if index + 1 < words.count, word.allSatisfy(isNumeric),
        units[words[index + 1].lowercased()] != nil
      {
        word += words[index + 1]
        used = 2
      }
      guard let seconds = seconds(in: word, bare: &bare) else { break }
      total += seconds
      index += used
    }
    // Int(_:) traps past Int.max, and past 2^53 a Double no longer counts whole seconds.
    guard total < 1e15 else { return nil }
    let rounded = Int(total.rounded())
    guard index > 0, rounded >= 1 else { return nil }
    let label =
      index < words.count
      ? String(text[words[index].startIndex...]).trimmingCharacters(in: .whitespaces) : ""
    return TimerSpec(seconds: rounded, label: label)
  }

  /// A duration as typed, like `1h 30m` or `45s`.
  public static func format(_ seconds: Int) -> String {
    let parts = [(seconds / 3600, "h"), (seconds % 3600 / 60, "m"), (seconds % 60, "s")]
      .filter { $0.0 > 0 }.map { "\($0.0)\($0.1)" }
    return parts.isEmpty ? "0s" : parts.joined(separator: " ")
  }

  /// A time of day in 24-hour form, like `14:30`.
  public static func time(_ date: Date, calendar: Calendar = .current) -> String {
    let parts = calendar.dateComponents([.hour, .minute], from: date)
    return String(format: "%02d:%02d", parts.hour ?? 0, parts.minute ?? 0)
  }

  /// Time left on a clock, like `4:05` or `1:02:03`; never negative.
  public static func clock(_ seconds: Int) -> String {
    let s = max(0, seconds)
    let (h, m, rest) = (s / 3600, s % 3600 / 60, s % 60)
    return h > 0
      ? String(format: "%d:%02d:%02d", h, m, rest) : String(format: "%d:%02d", m, rest)
  }

  /// An alarm if `words` start with a time of day, optionally after `at`.
  private static func alarm(
    _ words: [Substring], text: String, now: Date, calendar: Calendar
  ) -> TimerSpec? {
    var index = words.first?.lowercased() == "at" ? 1 : 0
    guard index < words.count else { return nil }
    var word = words[index].lowercased()
    index += 1
    if index < words.count, ["am", "pm"].contains(words[index].lowercased()) {
      word += words[index].lowercased()
      index += 1
    }
    guard let (hour, minute) = timeOfDay(word),
      let until = calendar.nextDate(
        after: now, matching: DateComponents(hour: hour, minute: minute, second: 0),
        matchingPolicy: .nextTime)
    else { return nil }
    let label =
      index < words.count
      ? String(text[words[index].startIndex...]).trimmingCharacters(in: .whitespaces) : ""
    return TimerSpec(
      seconds: Int(until.timeIntervalSince(now).rounded(.up)), label: label, until: until)
  }

  /// Hour and minute in `14:30`, `2pm` or `2:30pm`.
  private static func timeOfDay(_ word: String) -> (Int, Int)? {
    var rest = Substring(word)
    var meridiem: String?
    if let suffix = ["am", "pm"].first(where: { rest.hasSuffix($0) }) {
      meridiem = suffix
      rest = rest.dropLast(2)
    }
    let parts = rest.split(separator: ":", omittingEmptySubsequences: false)
    guard (1...2).contains(parts.count), parts.count == 2 || meridiem != nil,
      parts.allSatisfy({
        !$0.isEmpty && $0.count <= 2 && $0.allSatisfy { $0.isASCII && $0.isNumber }
      }),
      parts.count == 1 || parts[1].count == 2,
      var hour = Int(parts[0]), let minute = parts.count == 2 ? Int(parts[1]) : 0,
      (0..<60).contains(minute)
    else { return nil }
    if let meridiem {
      guard (1...12).contains(hour) else { return nil }
      hour = hour % 12 + (meridiem == "pm" ? 12 : 0)
    }
    guard (0..<24).contains(hour) else { return nil }
    return (hour, minute)
  }

  private static func isNumeric(_ c: Character) -> Bool { c.isASCII && (c.isNumber || c == ".") }

  /// Seconds in one word like `10m`, `1h30m`, `1h30` or `5`. `bare` is the unit a number
  /// without one means; it steps down after each unit.
  private static func seconds(in word: String, bare: inout Int) -> Double? {
    var rest = Substring(word)
    var total = 0.0
    while !rest.isEmpty {
      let number = rest.prefix(while: isNumeric)
      guard !number.isEmpty, let value = Double(number) else { return nil }
      rest = rest.dropFirst(number.count)
      let name = rest.prefix(while: \.isLetter)
      rest = rest.dropFirst(name.count)
      let unit: Int
      if name.isEmpty {
        guard rest.isEmpty else { return nil }
        unit = bare
      } else {
        guard let known = units[name.lowercased()] else { return nil }
        unit = known
      }
      total += value * Double(unit)
      bare = max(1, unit / 60)
    }
    return total
  }
}
