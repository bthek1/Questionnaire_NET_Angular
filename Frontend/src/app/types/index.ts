export interface FormType {
  id: string
  title: string
  formJson?: object
  createdAt: string
  updatedAt: string
}

export interface Form {
  id: string
  formTypeId: string
  formType?: FormType
  name: string
  shareToken: string
  answers: Record<string, unknown>
  metrics?: Record<string, unknown>
  submittedAt: string | null
  surveyJsonSnapshot?: object
  createdAt: string
  updatedAt: string
}

export interface BatteryType {
  id: string
  title: string
  description?: string
  formTypeIds: string[]
  createdAt: string
  updatedAt: string
}

export interface BatterySlot {
  order: number
  formId: string
  shareToken: string
  formTypeName: string
  submittedAt: string | null
}

export interface Battery {
  id: string
  batteryTypeId: string
  batteryTypeName: string
  name: string
  shareToken: string
  forms: BatterySlot[]
  isComplete: boolean
  createdAt: string
  updatedAt: string
}
