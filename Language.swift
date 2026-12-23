import Foundation

enum AppLanguage {
    static let system = Locale.preferredLanguages.first?.hasPrefix("zh") == true ? "zh" : "en"
    static var current: String { UserDefaults.standard.string(forKey: "language") ?? system }
    static let english: [String: String] = {
        guard let url = Bundle.main.url(forResource: "English", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let entries = try? JSONDecoder().decode([String: String].self, from: data) else { return [:] }
        return entries
    }()
}

func tr(_ key: String, _ value: String? = nil) -> String {
    let text = AppLanguage.current == "en" ? AppLanguage.english[key] ?? key : key
    return value.map { text.replacingOccurrences(of: "{0}", with: $0) } ?? text
}
