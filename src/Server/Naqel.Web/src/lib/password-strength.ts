// How strong a password is, only to show it: any password is taken. A rough estimate of the guesses it takes, from its
// length and the kinds of characters in it, where repeats, runs (abc, 321) and well-known passwords count for little.

export type PasswordStrength = 'weak' | 'fair' | 'good' | 'strong'

export const strengths: readonly PasswordStrength[] = ['weak', 'fair', 'good', 'strong']

// Among the most used passwords and the words in them, as typed and in German, lower case
const common = [
  'password', 'passwort', 'pass', 'qwerty', 'qwertz', 'azerty', 'asdf', 'admin', 'administrator', 'root', 'user',
  'guest', 'test', 'login', 'letmein', 'welcome', 'willkommen', 'hello', 'hallo', 'secret', 'geheim', 'default',
  'changeme', 'iloveyou', 'monkey', 'dragon', 'master', 'shadow', 'sunshine', 'princess', 'football', 'fussball',
  'baseball', 'superman', 'batman', 'starwars', 'freedom', 'whatever', 'trustno', 'summer', 'winter', 'sommer',
  'spring', 'autumn', 'server', 'naqel', 'abc',
]

// Digits and symbols that stand for letters, so p@ssw0rd is still password
const lookalikes: Record<string, string> = { '0': 'o', '1': 'i', '3': 'e', '4': 'a', '5': 's', '7': 't', '@': 'a', $: 's', '!': 'i' }

function poolOf(characters: string[]): number {
  let pool = 0
  if (characters.some((c) => /\p{Ll}/u.test(c))) pool += 26
  if (characters.some((c) => /\p{Lu}/u.test(c))) pool += 26
  if (characters.some((c) => /[0-9]/.test(c))) pool += 10
  if (characters.some((c) => /[\x20-\x2f\x3a-\x40\x5b-\x60\x7b-\x7e]/.test(c))) pool += 33
  // Letters of scripts without case, such as Arabic, and anything else
  if (characters.some((c) => !/[\x20-\x7e]/.test(c) && !/\p{Ll}|\p{Lu}/u.test(c))) pool += 40
  return pool
}

/** How strong a password looks, or null for none. */
export function passwordStrength(password: string): PasswordStrength | null {
  const characters = [...password]
  if (characters.length === 0) return null

  // A character the same as the one before it, or next to it in a run, adds little
  let length = 0
  characters.forEach((character, index) => {
    const step = index === 0 ? NaN : character.codePointAt(0)! - characters[index - 1]!.codePointAt(0)!
    length += Math.abs(step) <= 1 ? 0.25 : 1
  })

  // A well-known word counts as one character; a password that's only one, with digits or symbols around it, is weak
  const plain = characters.map((c) => lookalikes[c] ?? c.toLowerCase()).join('')
  if (common.includes(plain.replace(/^[^\p{L}]+|[^\p{L}]+$/gu, '')) || common.includes(password.toLowerCase().replace(/^[^\p{L}]+|[^\p{L}]+$/gu, ''))) {
    return 'weak'
  }
  for (const word of common) {
    if (word.length >= 4 && plain.includes(word)) length -= word.length - 1
  }

  const bits = Math.max(length, 1) * Math.log2(poolOf(characters))
  if (bits < 30) return 'weak'
  if (bits < 45) return 'fair'
  if (bits < 64) return 'good'
  return 'strong'
}
