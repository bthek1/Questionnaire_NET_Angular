import type { Battery } from '@/types'

export type FormStatus = 'pending' | 'in_progress' | 'submitted'

// The API sets startedAt when the first event is stored, so a form with any
// history is in progress until it is submitted.
export function formStatus(form: {
  startedAt?: string | null
  submittedAt?: string | null
}): FormStatus {
  if (form.submittedAt) return 'submitted'
  return form.startedAt ? 'in_progress' : 'pending'
}

export const FORM_STATUS_LABEL: Record<FormStatus, string> = {
  pending: 'Pending',
  in_progress: 'In progress',
  submitted: 'Submitted',
}

/** A battery is in progress once any slot has history; it is done when all are submitted. */
export function batteryStatus(battery: Pick<Battery, 'forms' | 'isComplete'>): FormStatus {
  if (battery.isComplete) return 'submitted'
  return battery.forms.some((slot) => formStatus(slot) !== 'pending') ? 'in_progress' : 'pending'
}
