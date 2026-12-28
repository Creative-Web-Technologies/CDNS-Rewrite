// The four details people may change in Settings. Mirrors the server's
// ProfileValidator, which signup and Master activation use too.
export const DETAIL_FIELDS = ['firstName', 'lastName', 'mobile', 'designation'];

export const DETAIL_MESSAGES = {
  firstName: 'Enter a valid first name (letters, spaces, hyphens, apostrophes and dots only; max 50 characters).',
  lastName: 'Enter a valid last name (letters, spaces, hyphens, apostrophes and dots only; max 50 characters).',
  mobile: 'Enter a valid mobile number (8–15 digits, with an optional + at the start).',
  designation: 'Enter a designation (max 100 characters).',
};
const HIDDEN_CHARACTER_MESSAGE = 'Remove tabs and other hidden characters from the designation.';

/** The values as they will be saved: trimmed, and no spaces in the mobile number. */
export function cleanDetails(values) {
  return {
    firstName: values.firstName.trim(),
    lastName: values.lastName.trim(),
    mobile: values.mobile.replace(/\s/g, ''),
    designation: values.designation.trim(),
  };
}

const isName = (v) => v.length > 0 && v.length <= 50 && /^[A-Za-z\s\-'.]+$/.test(v);

/** Checks cleaned values. Returns { field: message } for each invalid field; empty when all are valid. */
export function validateDetails({ firstName, lastName, mobile, designation }) {
  const errors = {};
  if (!isName(firstName)) errors.firstName = DETAIL_MESSAGES.firstName;
  if (!isName(lastName)) errors.lastName = DETAIL_MESSAGES.lastName;
  if (!/^\+?\d{8,15}$/.test(mobile)) errors.mobile = DETAIL_MESSAGES.mobile;
  if (!designation || designation.length > 100) errors.designation = DETAIL_MESSAGES.designation;
  else if (/\p{Cc}/u.test(designation)) errors.designation = HIDDEN_CHARACTER_MESSAGE;
  return errors;
}
